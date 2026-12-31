using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Weltgleis.Core.Network;
using Weltgleis.Game.Touch;
using Weltgleis.Game.Trains;
using Weltgleis.Geo;

namespace Weltgleis.Game;

/// <summary>What the game shows at the start: the routes, and the way to the downloads and the route creator.</summary>
public partial class Menu : CanvasLayer
{
    // Reading it takes a moment, so it is kept while the player drives.
    private static RailNetwork? _overview;

    private readonly Library _library;
    private readonly RoutesPage _routes;
    private readonly DownloadsPage _downloads;
    private readonly CreatorPage _creator;
    private readonly SceneryPage _scenery;
    private readonly SettingsPage _settings;
    private readonly VehiclesPage _vehicles;
    private readonly TrainPage _train;
    private readonly Page[] _pages;
    // The route that a train is being put together for.
    private (string Id, string Name)? _next;
    private readonly Page _start;

    /// <param name="drive">Called with the id and the name of a route and the train for it.</param>
    /// <param name="edit">Called with the id and the name of a route that is to be edited.</param>
    /// <param name="restyle">Called when the menu has to be made again because it looks different now.</param>
    public Menu(Library library, Action<string, string, IReadOnlyList<Carriage>> drive, Action<string, string> edit, string message,
        Action restyle, bool settings = false)
    {
        _library = library;
        _routes = new RoutesPage(library, ChooseTrain, edit, page => Show(page switch
        {
            "downloads" => _downloads!,
            "vehicles" => _vehicles!,
            "scenery" => _scenery!,
            "settings" => _settings!,
            _ => _creator!,
        }), message);
        _downloads = new DownloadsPage(library, () => Show(_routes), () => Show(_creator!), ReadOverview);
        _creator = new CreatorPage(library, () => Show(_routes), ChooseTrain);
        _scenery = new SceneryPage(library, () => Show(_routes));
        _settings = new SettingsPage(library, () => Show(_routes), restyle);
        _start = settings ? _settings : _routes;
        // Back to the train, if that is where the player came from.
        _vehicles = new VehiclesPage(library, () => Show(_next is null ? _routes : _train!));
        _train = new TrainPage(library, () => Show(_routes), train => drive(_next!.Value.Id, _next.Value.Name, train), () => Show(_vehicles));
        _pages = [_routes, _downloads, _creator, _scenery, _settings, _vehicles, _train];
    }

    public override void _Ready()
    {
        foreach (var page in _pages) AddChild(page);
        Show(_start);
        if (_overview is null) ReadOverview();
        else _downloads.Overview = _overview;
    }

    private void ChooseTrain(string id, string name)
    {
        _next = (id, name);
        Show(_train);
        _train.SetRoute(name, () => RouteLine.Between(new TrackGraph(_library.LoadNetwork(id))).HasCatenary());
    }

    private void Show(Page page)
    {
        if (page == _routes) _next = null;
        foreach (var other in _pages)
        {
            other.Visible = other == page;
            other.ProcessMode = other == page ? ProcessModeEnum.Inherit : ProcessModeEnum.Disabled;
        }
        page.Open();
    }

    private async void ReadOverview()
    {
        try
        {
            _overview = await Task.Run(_library.LoadOverview);
            if (IsInstanceValid(this)) _downloads.Overview = _overview;
        }
        catch (Exception e)
        {
            GD.PushError($"Railway map: {e.Message}");
        }
    }
}

/// <summary>The routes that can be driven.</summary>
public partial class RoutesPage(Library library, Action<string, string> drive, Action<string, string> edit, Action<string> goTo, string message)
    : Page(library, "Weltgleis")
{
    private VBoxContainer _list = null!;

    protected override void Fill()
    {
        Column.AddChild(new Label { Text = "Routes" });
        if (message.Length > 0) Column.AddChild(Text(message));
        _list = AddList();

        Column.AddChild(new HSeparator());
        Column.AddChild(Button("Downloads", () => goTo("downloads")));
        Column.AddChild(Button("Vehicles", () => goTo("vehicles")));
        Column.AddChild(Button("Route Creator", () => goTo("creator")));
        Column.AddChild(Button("Scenery", () => goTo("scenery")));
        Column.AddChild(Button("Settings", () => goTo("settings")));
        if (!TouchMode.IsTablet) Column.AddChild(Button("Quit", () => GetTree().Quit()));
        Map.Style = section => new RailMap.Look(Downloaded, 4);
    }

    public override void Open()
    {
        Clear(_list);
        foreach (var route in Library.List())
        {
            var start = Button($"{route.Name}\n{route.Details}", () => drive(route.Id, route.Name));
            var change = Button("Edit", () => edit(route.Id, route.Name));
            var delete = DeleteButton("Delete", () =>
            {
                Library.Routes.Delete(route.Id);
                Open();
            });
            // The editor needs a mouse and a keyboard.
            _list.AddChild(TouchMode.IsOn ? Row(start, delete) : Row(start, change, delete));
        }
        if (_list.GetChildCount() == 0)
            _list.AddChild(Text("There are no routes here yet. Open \"Downloads\" and choose the part of the railway that you want to drive on. "
                + "The \"Route Creator\" then makes a route from it."));

        var network = Library.Sections.Network();
        Map.Show(network);
        Map.LookAt(network.Sections.SelectMany(s => s.Points));
    }
}
