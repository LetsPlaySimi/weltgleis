using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Weltgleis.Game.Style;
using Weltgleis.Game.Touch;
using Weltgleis.Geo;

namespace Weltgleis.Game;

/// <summary>The railway network, of which sections can be downloaded and deleted.</summary>
public partial class DownloadsPage(Library library, Action back, Action create, Action scenery, Action reload) : Page(library, "Route Downloads", back)
{
    private const double LargestArea = 1.6; // degrees from north to south that can be asked for at once

    private static readonly Color Unfinished = Design.Amber;

    private readonly HashSet<string> _chosen = [];
    private readonly JobBar _job = new();
    private NetworkSection? _last;
    private RailNetwork _overview = new() { Stations = [], Sections = [] };
    private RailNetwork _shown = new() { Stations = [], Sections = [] };
    private Dictionary<string, SectionInfo> _there = [];
    private Dictionary<long, string> _names = [];
    private Label _hint = null!, _selection = null!, _storage = null!;
    private IconButton _download = null!;
    private Button _delete = null!, _clear = null!, _continue = null!, _area = null!;
    private VBoxContainer _list = null!;
    // Does what Shift does with a keyboard.
    private readonly CheckBox _between = new() { Text = "Also take everything in between", FocusMode = FocusModeEnum.None, Visible = TouchMode.IsOn };

    /// <summary>All that is known of the network. Arrives a moment after the start.</summary>
    public RailNetwork Overview
    {
        set
        {
            _overview = value;
            if (IsNodeReady()) Refresh();
        }
    }

    protected override void Fill()
    {
        _hint = Text();
        _hint.CustomMinimumSize = new Vector2(100, 78);
        _selection = Text();
        _download = Button(Glyph.Download, "Download", Download, DesignTheme.Primary);
        _delete = DeleteButton("Delete the chosen ones", () => Delete(_chosen.Where(_there.ContainsKey).ToList()));
        _clear = Button("Choose nothing", () =>
        {
            _chosen.Clear();
            _last = null;
            Update();
        });
        _continue = Button("Continue the unfinished download", () => Start());
        _continue.ThemeTypeVariation = DesignTheme.Solid;
        _area = Button("Load the railways of this area", LoadArea);
        _storage = Text();
        foreach (var control in new Control[] { _hint, _between, _selection, _download, _delete, _clear, _job, _continue, new HSeparator(),
            new Label { Text = "On this computer", ThemeTypeVariation = DesignTheme.Heading } }) Column.AddChild(control);
        _list = AddList();
        _storage.ThemeTypeVariation = DesignTheme.Note;
        foreach (var control in new Control[] { _storage, _area }) Column.AddChild(control);
        Corner.AddThemeConstantOverride("separation", 16);
        Corner.AddChild(Button(Glyph.Tree, "Scenery from others", scenery));
        Corner.AddChild(Button(Glyph.Route, "Route Creator", create));

        _job.Finished += _ =>
        {
            _chosen.RemoveWhere(id => Library.Sections.List().Any(i => i.Complete && i.Section.Id == id));
            Refresh();
        };
        Map.SectionClicked += (section, shift) => Choose(section, shift || _between.ButtonPressed);
        Map.Style = section => _chosen.Contains(section.Id) ? new(Chosen, 7)
            : _there.TryGetValue(section.Id, out var info) ? new(info.Complete ? Downloaded : Unfinished, 5)
            : new(ColourOf(section), 2.5f);
    }

    public override void Open() => Refresh();

    /// <summary>Reads again what is on the disk.</summary>
    private void Refresh()
    {
        var infos = Library.Sections.List();
        _there = infos.ToDictionary(i => i.Section.Id);
        // What is downloaded stays visible even if the overview no longer has it.
        _shown = RailNetwork.Combine([
            new RailNetwork { Stations = infos.SelectMany(i => i.Stations).ToArray(), Sections = infos.Select(i => i.Section).ToArray() },
            _overview]);
        _names = _shown.Stations.ToDictionary(s => s.Id, s => s.Name);
        Map.Show(_shown);

        Clear(_list);
        foreach (var info in infos)
        {
            var id = info.Section.Id;
            var size = $"{info.Section.Length / 1000:0.0} km, {Library.Sections.SizeOf(info) / 1e6:0} MB{(info.Outdated ? ", update available" : info.Complete ? "" : ", unfinished")}";
            _list.AddChild(Row(Button($"{info.Name}\n{size}", () => Map.LookAt(info.Section.Points)), DeleteButton("Delete", () => Delete([id]))));
        }
        if (infos.Count == 0) _list.AddChild(Text("Nothing yet."));
        var free = Downloader.FreeSpace(Library.Sections.Heights) is { } bytes ? $", {bytes / 1e9:0} GB free" : "";
        _storage.Text = $"Heights and tracks together {RouteStore.SizeOf(Library.Sections.Heights) / 1e6:0} MB{free}. Made routes stay when a section is deleted.";
        Update();
    }

    private void Update()
    {
        var chosen = _shown.Sections.Where(s => _chosen.Contains(s.Id)).ToList();
        var missing = chosen.Where(s => !(_there.TryGetValue(s.Id, out var info) && info.Complete)).ToList();
        _selection.Text = chosen.Count == 0 ? "" : $"{(chosen.Count == 1 ? "1 section" : $"{chosen.Count} sections")}, {chosen.Sum(s => s.Length) / 1000:0} km";
        _selection.Visible = _clear.Visible = chosen.Count > 0;
        _download.Visible = missing.Count > 0;
        _download.Text = $"Download {missing.Sum(s => s.Length) / 1000:0} km (about {missing.Sum(SectionDownloader.Estimate) / 1e6:0} MB)";
        // Again, now that the text is another one.
        _download.Glyph = Glyph.Download;
        _delete.Visible = chosen.Any(s => _there.ContainsKey(s.Id));
        Map.QueueRedraw();
    }

    public override void _Process(double delta)
    {
        _hint.Text = Map.Pointed is { } section
            ? $"{Describe(section)}\n{section.Length / 1000:0.0} km, {(section.Electrified ? "with overhead line" : "without overhead line: diesel")}"
            : $"{TouchMode.Click} a section of the network to choose it. {(TouchMode.IsOn ? "" : "Shift + click also takes everything in between. ")}Green is downloaded, brown has no overhead line.";
        var busy = Job.IsBusy;
        _download.Disabled = _delete.Disabled = _continue.Disabled = busy;
        foreach (var row in _list.GetChildren().OfType<HBoxContainer>()) row.GetChild<Button>(1).Disabled = busy;
        _continue.Visible = !busy && _there.Values.Any(i => !i.Complete || i.Outdated);
        _continue.Text = _there.Values.Any(i => !i.Complete) ? "Continue the unfinished download" : "Update the map data (towns, roads, platforms)";
        var view = Map.View();
        var small = view.North - view.South < LargestArea;
        _area.Disabled = busy || !small;
        _area.Text = small ? "Load the railways of this area" : "Load more railways (zoom in first)";
        _area.TooltipText = "For places outside Germany, whose railways come with the game.";
    }

    private string Describe(NetworkSection section)
    {
        var names = section.Stations.Select(id => _names.GetValueOrDefault(id, "?")).ToList();
        return names.Count <= 5 ? string.Join(" – ", names) : $"{names[0]} – {names[1]} – ... – {names[^2]} – {names[^1]}";
    }

    private void Choose(NetworkSection section, bool andBetween)
    {
        if (andBetween && _last is { } last && last != section)
        {
            // The shortest connection between any two of their ends.
            var way = new[] { last.Stations[0], last.Stations[^1] }
                .SelectMany(a => new[] { section.Stations[0], section.Stations[^1] }, (a, b) => a == b ? [] : _shown.Connect([a, b]))
                .OfType<IReadOnlyList<NetworkSection>>().MinBy(w => w.Sum(s => s.Length));
            if (way is null) _job.Message = "These sections are not connected.";
            foreach (var between in (way ?? []).Append(section)) _chosen.Add(between.Id);
        }
        else if (!_chosen.Remove(section.Id)) _chosen.Add(section.Id);
        _last = section;
        Update();
    }

    private void Download()
    {
        new SectionDownloader(Library.Sections, Library.Addresses).Want(_shown.Sections.Where(s => _chosen.Contains(s.Id)), _shown);
        Start();
        Refresh();
    }

    private void Start() => Job.Start(async (progress, cancel) =>
    {
        await new SectionDownloader(Library.Sections, Library.Addresses).DownloadAsync(progress, cancel);
        var lines = Library.Sections.Network().Sections.Select(s => s.Points.AsEnumerable()).ToList();
        return $"Downloaded. The Route Creator can use it now. {await Library.FetchPacksAsync(lines, progress, cancel)}".TrimEnd();
    });

    private void Delete(IReadOnlyCollection<string> ids)
    {
        if (Job.IsBusy) return;
        Library.Sections.Delete(ids);
        _chosen.ExceptWith(ids);
        Refresh();
    }

    private void LoadArea()
    {
        var area = Map.View();
        Job.Start(async (progress, cancel) =>
        {
            await Library.Overview.AddAsync(area, Library.Addresses, progress, cancel);
            Callable.From(reload).CallDeferred();
            return "The railways of this area are on the map.";
        });
    }
}
