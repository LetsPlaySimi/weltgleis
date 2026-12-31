using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Weltgleis.Core.Network;
using Weltgleis.Game.Style;
using Weltgleis.Game.Trains;
using Weltgleis.Geo;

namespace Weltgleis.Game;

/// <summary>What the game shows at the start: the main menu and the pages behind it.</summary>
public partial class Menu : CanvasLayer
{
    // Reading it takes a moment, so it is kept while the player drives.
    private static RailNetwork? _overview;

    private readonly Library _library;
    private readonly Backdrop _backdrop = new();
    private readonly MainPage _main;
    private readonly RoutesPage _routes;
    private readonly DownloadsPage _downloads;
    private readonly CreatorPage _creator;
    private readonly SceneryPage _scenery;
    private readonly SceneryEditorPage _editor;
    private readonly SettingsPage _settings;
    private readonly FleetPage _fleet;
    private readonly VehiclesPage _vehicles;
    private readonly TrainPage _train;
    private readonly Control[] _pages;
    // The route that a train is being put together for.
    private (string Id, string Name)? _next;
    private Control _start = null!;

    /// <param name="drive">Called with the id and the name of a route and the train for it.</param>
    /// <param name="edit">Called with the id and the name of a route that is to be edited, and the place on its line to start at.</param>
    /// <param name="restyle">Called when the menu has to be made again because it looks different now.</param>
    public Menu(Library library, Action<string, string, IReadOnlyList<Carriage>> drive, Action<string, string, double> edit, string message,
        Action restyle, bool settings = false)
    {
        _library = library;
        void Home() => Show(_main!);
        _main = new MainPage(library, new MainPage.Actions(
            Play: () => Show(_routes!),
            Continue: route => ChooseTrain(route.Id, route.Name),
            Fleet: () => Show(_fleet!),
            TrainDownloads: () => Show(_vehicles!),
            RouteDownloads: () => Show(_downloads!),
            RouteCreator: () => Show(_creator!),
            SceneryEditor: () => Show(_editor!),
            Settings: () => Show(_settings!)), message);
        _routes = new RoutesPage(library, Home, ChooseTrain, () => Show(_downloads!), () => Show(_creator!));
        _downloads = new DownloadsPage(library, Home, () => Show(_creator!), () => Show(_scenery!), ReadOverview);
        _creator = new CreatorPage(library, Home, ChooseTrain);
        _scenery = new SceneryPage(library, () => Show(_downloads));
        _editor = new SceneryEditorPage(library, Home, edit);
        _settings = new SettingsPage(library, Home, restyle);
        _fleet = new FleetPage(library, Home, () => Show(_vehicles!), DriveThis);
        // Back to the train, if that is where the player came from.
        _vehicles = new VehiclesPage(library, () => Show(_next is null ? _main : _train!), () => Show(_fleet));
        _train = new TrainPage(library, () => Show(_routes), train => drive(_next!.Value.Id, _next.Value.Name, train), () => Show(_vehicles));
        _pages = [_main, _routes, _downloads, _creator, _scenery, _editor, _settings, _fleet, _vehicles, _train];
        _start = settings ? _settings : _main;
    }

    public override void _Ready()
    {
        AddChild(_backdrop);
        foreach (var page in _pages) AddChild(page);
        Show(_start);
        if (_overview is null) ReadOverview();
        else _downloads.Overview = _overview;
    }

    private void ChooseTrain(string id, string name)
    {
        _next = (id, name);
        Design.Change(Design.Settings with { LastRoute = id });
        Show(_train);
        _train.SetRoute(name, () => RouteLine.Between(new TrackGraph(_library.LoadNetwork(id))).HasCatenary());
    }

    /// <summary>A vehicle of the fleet is to be driven: it goes on the track, and a route is needed.</summary>
    private void DriveThis(Carriage carriage)
    {
        _train.Put(carriage);
        Show(_routes);
    }

    private void Show(Control page)
    {
        if (page == _main || page == _routes) _next = null;
        if (page == _main) _train.Put(null);
        // A new page comes in quickly, not at once.
        page.Modulate = new Color(1, 1, 1, 0);
        page.CreateTween().TweenProperty(page, "modulate:a", 1.0, 0.15);
        _backdrop.Dim(page != _main);
        foreach (var other in _pages)
        {
            other.Visible = other == page;
            other.ProcessMode = other == page ? ProcessModeEnum.Inherit : ProcessModeEnum.Disabled;
        }
        if (page == _train) _vehicles.BackText = "Your train";
        else if (page == _main) _vehicles.BackText = "Menu";
        if (page is Page behind) behind.Open();
        else _main.Open();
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
