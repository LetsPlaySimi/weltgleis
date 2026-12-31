using System;
using System.Linq;
using Godot;
using Weltgleis.Game.Style;
using Weltgleis.Geo;
using Weltgleis.Geo.Packs;

namespace Weltgleis.Game;

/// <summary>The scenery packs: what is on this computer, what there is, and which of them are wanted.</summary>
public partial class SceneryPage(Library library, Action back) : Page(library, "Scenery", back)
{
    private readonly JobBar _job = new();
    private VBoxContainer _list = null!;
    private LineEdit _search = null!;
    private CheckButton _automatic = null!;

    protected override void Fill()
    {
        Column.AddChild(Text("Packs with stations and landscape that others have built by hand. The game downloads them for the lines that you use. "
            + "To build something yourself, open \"Scenery Editor\" in the main menu."));
        _automatic = new CheckButton { Text = "Download scenery automatically", FocusMode = FocusModeEnum.None };
        _automatic.Toggled += on => Library.Packs.Settings = Library.Packs.Settings with { Automatic = on };
        _search = new LineEdit { PlaceholderText = "Find a place", ClearButtonEnabled = true };
        _search.TextChanged += _ => Refresh();
        foreach (var control in new Control[] { _automatic, _job, _search }) Column.AddChild(control);
        _list = AddList();
        BackText = "Route Downloads";
        Corner.AddChild(Button(Glyph.Refresh, "Look for new ones", Look));
        _job.Finished += _ => Refresh();
    }

    public override void Open()
    {
        _automatic.SetPressedNoSignal(Library.Packs.Settings.Automatic);
        Map.Show(Library.Sections.Network());
        Refresh();
        if (!Job.IsBusy) Look();
    }

    private void Look() => Job.Start(async (progress, cancel) =>
    {
        progress.Report(new("Looking for scenery", 0, 0));
        using var downloader = new PackDownloader(Library.Packs, Library.Addresses);
        return await downloader.RefreshAsync(cancel) ? "" : "No connection to the list of scenery. This is what was there last time.";
    });

    private void Refresh()
    {
        Clear(_list);
        var packs = Library.Packs;
        var (off, installed, own) = (packs.Settings.Off, packs.Installed().ToDictionary(e => e.Id), packs.Own());
        bool Wanted(string name) => name.Contains(_search.Text, StringComparison.CurrentCultureIgnoreCase);

        if (own.Any(p => Wanted(p.Info.Name))) _list.AddChild(new Label { Text = "Made by you", ThemeTypeVariation = DesignTheme.Heading });
        foreach (var pack in own.Where(p => Wanted(p.Info.Name)))
        {
            var row = Row(Button($"{pack.Info.Name}\n{pack.Changes.Objects.Length} things", () => LookAt(pack.Info.Area)), Button("Folder", () => OS.ShellOpen(pack.Folder)),
                DeleteButton("Delete", () =>
                {
                    packs.DeleteOwn(pack.Info.Id);
                    Refresh();
                }));
            _list.AddChild(row);
        }

        var all = packs.Index.Packs.Where(p => Wanted(p.Name)).OrderBy(p => p.Name, StringComparer.CurrentCulture).ToList();
        _list.AddChild(new Label { Text = "Made by others", ThemeTypeVariation = DesignTheme.Heading });
        if (all.Count == 0) _list.AddChild(Text("Nothing here yet."));
        foreach (var pack in all.Take(200))
        {
            var state = off.Contains(pack.Id) ? "switched off" : !pack.IsKnownFormat ? "needs a newer version of the game" : installed.ContainsKey(pack.Id) ? "on this computer" : $"{pack.Size / 1e6:0.0} MB";
            var show = Button($"{pack.Name}\nby {string.Join(", ", pack.Authors)}, {state}", () => LookAt(pack.Area));
            show.TooltipText = $"{pack.Description}\n{pack.License}".Trim();
            var isOff = off.Contains(pack.Id);
            _list.AddChild(Row(show, Button(isOff ? "Switch on" : "Switch off", () =>
            {
                packs.Switch(pack.Id, isOff);
                // Switched on again, it comes back with the next route through its area.
                if (!isOff) packs.Remove(pack.Id);
                Refresh();
            })));
        }
    }

    private void LookAt(double[] area)
    {
        var box = GeoBox.Around([new GeoPoint(area[0], area[1]), new GeoPoint(area[2], area[3])], 1500);
        Map.LookAt([new GeoPoint(box.South, box.West), new GeoPoint(box.North, box.East)]);
    }
}
