using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Weltgleis.Game.Style;
using Weltgleis.Game.Touch;
using Weltgleis.Geo;
using Weltgleis.Geo.Packs;

namespace Weltgleis.Game;

/// <summary>Makes routes over the downloaded sections: the stations in the order in which the train passes them.</summary>
public partial class CreatorPage(Library library, Action back, Action<string, string> drive) : Page(library, "Route Creator", back)
{
    private readonly List<NetworkStation> _stops = [];
    private readonly JobBar _job = new();
    private RailNetwork _network = new() { Stations = [], Sections = [] };
    private HashSet<NetworkSection> _way = [];
    private RouteInfo? _made;
    private Label _hint = null!;
    private VBoxContainer _chosen = null!, _found = null!;
    private LineEdit _search = null!;
    private IconButton _create = null!, _drive = null!;

    protected override RailMap CreateMap() => new(Library.Tiles) { PicksStations = true };

    protected override void Fill()
    {
        _hint = Text();
        _chosen = new VBoxContainer();
        _chosen.AddThemeConstantOverride("separation", 6);
        _create = Button(Glyph.Plus, "Create the route", Create, DesignTheme.Primary);
        _drive = Button(Glyph.Play, "Drive it now", () => drive(_made!.Id, _made.Name), DesignTheme.Solid);
        _search = new LineEdit { PlaceholderText = "Find a station", ClearButtonEnabled = true };
        _search.TextChanged += _ => ListStations();
        foreach (var control in new Control[] { _hint, _chosen, _create, _job, _drive, _search }) Column.AddChild(control);
        _found = AddList();

        _job.Finished += _ => Update();
        Map.StationClicked += Add;
        Map.Style = section => _way.Contains(section) ? new(Chosen, 7) : new(ColourOf(section), 4);
    }

    public override void Open()
    {
        _network = Library.Sections.Network();
        _stops.RemoveAll(s => _network.Stations.All(o => o.Id != s.Id));
        Map.Show(_network);
        Map.LookAt((_stops.Count > 1 ? _stops.Select(s => s.At) : _network.Sections.SelectMany(s => s.Points)));
        ListStations();
        Update();
    }

    public override void _Process(double delta)
    {
        _create.Disabled = Job.IsBusy;
        _drive.Visible = !Job.IsBusy && _made is not null;
    }

    private void Add(NetworkStation station)
    {
        if (_stops.Count > 0 && _stops[^1].Id == station.Id) return;
        _stops.Add(station);
        _made = null;
        _job.Message = "";
        _search.Text = "";
        ListStations();
        Update();
    }

    private void Update()
    {
        Clear(_chosen);
        for (var i = 0; i < _stops.Count; i++)
        {
            var at = i;
            var what = i == 0 ? "from" : i == _stops.Count - 1 ? "to" : "via";
            var remove = Button(Glyph.Cross, "", () =>
            {
                _stops.RemoveAt(at);
                _made = null;
                Update();
            }, DesignTheme.Small);
            remove.TooltipText = "Remove";
            _chosen.AddChild(new StopRow(i + 1, what, _stops[i].Name, i == 0, i == _stops.Count - 1, remove));
        }

        var ids = _stops.Select(s => s.Id).ToList();
        var way = ids.Count > 1 ? _network.Connect(ids) : [];
        var direct = ids.Count > 1 ? _network.Connect(ids, reversing: true) : [];
        var length = way?.Sum(s => s.Length) ?? 0;
        _way = way?.ToHashSet() ?? [];
        _create.Visible = _stops.Count > 1 && way is not null;
        _create.Text = $"Create the route (at most {length / 1000:0} km)";
        _hint.Text = _network.Sections.Length == 0 ? "Nothing is downloaded yet. Choose some sections under Route Downloads first."
            : way is null && direct is not null ? "The train would have to change direction on this way, which is not possible yet."
            : way is null ? "These stations are not connected by what you have downloaded. Download the missing sections first."
            : _stops.Count < 2 ? $"{TouchMode.Click} the stations in the order in which you want to pass them: start, anything on the way, destination."
            : length > 1.3 * direct!.Sum(s => s.Length) ? "This is a detour: on the direct way the train would have to change direction, which is not possible yet."
            : $"{TouchMode.Click} another station to go on further. The train cannot change direction on the way yet.";
        Map.Numbered = _stops.ToList();
        Map.QueueRedraw();
    }

    private void ListStations()
    {
        Clear(_found);
        var matches = _network.Stations.Where(s => s.Name.Contains(_search.Text, StringComparison.CurrentCultureIgnoreCase))
            .OrderBy(s => s.Name, StringComparer.CurrentCulture);
        foreach (var station in matches.Take(100))
        {
            var row = new PickRow(station.Name);
            row.Pressed += () => Add(station);
            _found.AddChild(row);
        }
    }

    private void Create()
    {
        var stops = _stops.Select(s => s.Id).ToList();
        Job.Start(async (progress, cancel) =>
        {
            _made = await new RouteBuilder(Library.Routes, Library.Sections, Library.Addresses).BuildAsync(stops, progress, cancel);
            var news = await Library.FetchPacksAsync(PackStore.LineOf(Library.LoadNetwork(_made.Id)), progress, cancel);
            return $"{_made.Name} is ready: {_made.Length / 1000:0.0} km. It is in the main menu now. {news}".TrimEnd();
        });
    }
}
