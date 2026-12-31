using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Weltgleis.Core.Simulation;
using Weltgleis.Core.Units;
using Weltgleis.Core.Vehicles;
using Weltgleis.Game.Style;
using Weltgleis.Geo.Trains;

namespace Weltgleis.Game.Trains;

/// <summary>The downloads of vehicles: what there is on GitHub, livery by livery, and what is on this computer.</summary>
/// <param name="fleet">Leads to <see cref="FleetPage"/>.</param>
public partial class VehiclesPage(Library library, Action back, Action fleet) : Page(library, "Train Downloads", back, PageLayout.Wide)
{
    private const float PictureScale = 7.5f; // pixels per metre

    private static readonly (string Name, VehicleKind? Kind)[] Kinds =
        [("All", null), ("Locomotives", VehicleKind.Locomotive), ("Coaches", VehicleKind.Coach), ("Wagons", VehicleKind.Wagon)];

    private readonly JobBar _job = new();
    private readonly LineEdit _search = new() { PlaceholderText = "Find a vehicle or livery", ClearButtonEnabled = true, CustomMinimumSize = new Vector2(560, 0) };
    private VBoxContainer _list = null!;
    private IconButton _all = null!;
    private VehicleKind? _kind;

    protected override void Fill()
    {
        Corner.AddThemeConstantOverride("separation", 16);
        Corner.AddChild(Button(Glyph.Depot, "My Fleet", fleet));
        Corner.AddChild(Button(Glyph.Refresh, "Look for new ones", Look));
        _all = Button(Glyph.Download, "", () => Download(Missing()), DesignTheme.Primary);
        Corner.AddChild(_all);

        Column.AddChild(Text("Locomotives, coaches and wagons for your trains. Choose the liveries that you want to have. Updates come by themselves."));
        Column.AddChild(_job);
        var find = new HBoxContainer();
        find.AddThemeConstantOverride("separation", 16);
        find.AddChild(_search);
        find.AddChild(Segments(Kinds.Select(k => k.Name).ToArray(), 0, i =>
        {
            _kind = Kinds[i].Kind;
            Refresh();
        }));
        Column.AddChild(find);
        _search.TextChanged += _ => Refresh();
        _list = AddList();
        _job.Finished += _ => Refresh();
    }

    public override void Open()
    {
        Refresh();
        if (!Job.IsBusy) Look();
    }

    private void Look() => Job.Start(async (progress, cancel) =>
    {
        progress.Report(new("Looking for vehicles", 0, 0));
        using var downloader = new TrainDownloader(Library.Trains, Library.Addresses);
        if (!await downloader.RefreshAsync(cancel)) return "No connection to the list of vehicles. This is what was there last time.";
        await downloader.FetchPicturesAsync(cancel);
        var outdated = downloader.Outdated();
        await downloader.DownloadAsync(outdated, progress, cancel);
        return outdated.Count == 0 ? "" : $"Brought up to date: {string.Join(", ", outdated.Select(p => p.Vehicle.Name).Distinct())}.";
    });

    private void Download(IReadOnlyList<(VehicleEntry Vehicle, LiveryEntry Livery)> wanted)
    {
        var job = Job.Start(async (progress, cancel) =>
        {
            using var downloader = new TrainDownloader(Library.Trains, Library.Addresses);
            await downloader.DownloadAsync(wanted, progress, cancel);
            return wanted.Count == 1 ? $"{wanted[0].Vehicle.Name}, {wanted[0].Livery.Name} is ready." : $"{wanted.Count} liveries are ready.";
        });
        if (job is null) _job.Message = "Something else is being downloaded. Please wait until it is done.";
        Refresh();
    }

    private IReadOnlyList<(VehicleEntry Vehicle, LiveryEntry Livery)> Missing() => Library.Trains.Index.Vehicles.Where(v => v.IsKnownFormat)
        .SelectMany(v => v.Liveries.Where(l => !Library.Trains.Has(v.Id, l.Id)).Select(l => (v, l))).ToList();

    private void Refresh()
    {
        Clear(_list);
        var busy = Job.IsBusy;
        bool Wanted(string text) => text.Contains(_search.Text, StringComparison.CurrentCultureIgnoreCase);

        // Two columns, each filled where it is the shorter one.
        var columns = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        columns.AddThemeConstantOverride("separation", (int)Gap);
        var (sides, heights) = (new[] { new VBoxContainer(), new VBoxContainer() }, new int[2]);
        foreach (var side in sides)
        {
            side.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            side.AddThemeConstantOverride("separation", (int)Gap);
            columns.AddChild(side);
        }
        foreach (var vehicle in Library.Trains.Index.Vehicles.Where(v => _kind is null || v.Kind == _kind).OrderBy(v => v.Kind).ThenBy(v => v.Name, StringComparer.CurrentCulture))
        {
            var liveries = vehicle.Liveries.Where(l => Wanted($"{vehicle.Name} {l.Name}")).ToList();
            if (liveries.Count == 0) continue;
            var side = heights[0] <= heights[1] ? 0 : 1;
            sides[side].AddChild(Entry(vehicle, liveries, busy));
            heights[side] += 2 + liveries.Count;
        }
        if (heights[0] > 0)
        {
            // Air between the boxes and the bar that scrolls them.
            var room = new MarginContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            room.AddThemeConstantOverride("margin_right", 16);
            room.AddChild(columns);
            _list.AddChild(room);
        }
        else
        {
            columns.Free();
            _list.AddChild(Text(_search.Text.Length > 0 || _kind is not null ? "Nothing like this." : "Nothing here yet."));
        }

        var missing = Missing();
        _all.Visible = missing.Count > 1;
        _all.Disabled = busy;
        _all.Text = $"Download all {missing.Count}, {Bytes(missing.Select(m => m.Vehicle).Distinct().Sum(v => v.Size) + missing.Sum(m => m.Livery.Size))}";
        // Again, now that there is a text beside the sign.
        _all.Glyph = Glyph.Download;
    }

    private PanelContainer Entry(VehicleEntry vehicle, List<LiveryEntry> liveries, bool busy)
    {
        var panel = new PanelContainer { ThemeTypeVariation = DesignTheme.Framed };
        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 0);
        panel.AddChild(column);
        var band = new PanelContainer { ThemeTypeVariation = DesignTheme.Band };
        var name = new Label { Text = vehicle.Name, ThemeTypeVariation = DesignTheme.Heading };
        name.AddThemeColorOverride("font_color", Design.Colour.Paper);
        band.AddChild(name);
        column.AddChild(band);

        var about = Inside(column, 22, 12);
        var description = Text(vehicle.Description);
        description.ThemeTypeVariation = DesignTheme.Note;
        about.AddChild(description);
        var chips = new HFlowContainer();
        foreach (var text in new[]
                 {
                     $"{vehicle.Shape.Length:0.0} m", vehicle.Power is { } power ? $"{power / 1e6:0.0} MW" : "",
                     vehicle.MaxSpeed is { } speed ? $"up to {SpeedConversion.ToKilometresPerHour(speed):0} km/h" : "",
                 }.Where(t => t.Length > 0))
        {
            var chip = new PanelContainer { ThemeTypeVariation = DesignTheme.Chip };
            chip.AddChild(new Label { Text = text, ThemeTypeVariation = DesignTheme.Note });
            chips.AddChild(chip);
        }
        about.AddChild(chips);
        if (!vehicle.IsKnownFormat)
        {
            about.AddChild(Text("Needs a newer version of the game."));
            return panel;
        }
        foreach (var livery in liveries)
        {
            var rule = new HSeparator();
            rule.AddThemeConstantOverride("separation", 0);
            column.AddChild(rule);
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 20);
            Inside(column, 22, 8).AddChild(row);
            // As wide as the longest, so that the names stand below each other.
            var picture = new CenterContainer { CustomMinimumSize = new Vector2(27 * PictureScale, 0), MouseFilter = MouseFilterEnum.Ignore };
            picture.AddChild(new VehiclePicture(Library.Pictures.Of(Library.Trains, vehicle, livery), PictureScale));
            row.AddChild(picture);
            var there = Library.Trains.Has(vehicle.Id, livery.Id);
            var words = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ShrinkCenter, TooltipText = livery.License, MouseFilter = MouseFilterEnum.Pass };
            words.AddThemeConstantOverride("separation", 0);
            var title = Text(livery.Name);
            title.ThemeTypeVariation = DesignTheme.Strong;
            words.AddChild(title);
            var state = Text($"by {string.Join(", ", livery.Authors)}, {(there ? "on this computer" : Bytes(livery.Size + (Library.Trains.Has(vehicle.Id) ? 0 : vehicle.Size)))}");
            state.ThemeTypeVariation = DesignTheme.Note;
            words.AddChild(state);
            row.AddChild(words);
            var button = there
                ? DeleteButton("Delete", () =>
                {
                    Library.Trains.Remove(vehicle.Id, livery.Id);
                    Refresh();
                }, DesignTheme.Small)
                : Button(Glyph.Download, "Download", () => Download([(vehicle, livery)]), DesignTheme.Small);
            (button.Disabled, button.SizeFlagsVertical, button.CustomMinimumSize) = (busy, SizeFlags.ShrinkCenter, new Vector2(180, 62));
            row.AddChild(button);
        }
        return panel;
    }

    private static VBoxContainer Inside(Container into, int across, int down)
    {
        var margin = new MarginContainer();
        foreach (var (side, room) in new[] { ("left", across), ("right", across), ("top", down), ("bottom", down) }) margin.AddThemeConstantOverride($"margin_{side}", room);
        var column = new VBoxContainer();
        margin.AddChild(column);
        into.AddChild(margin);
        return column;
    }

    private static string Bytes(long bytes) => bytes < 100_000 ? $"{Math.Max(1, bytes / 1000)} kB" : $"{bytes / 1e6:0.0} MB";
}
