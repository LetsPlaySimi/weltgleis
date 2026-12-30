using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Weltgleis.Geo;

namespace Weltgleis.Game;

/// <summary>The train for the next drive.</summary>
/// <param name="Diesel">Null takes the electric locomotive wherever there is an overhead line all the way.</param>
public sealed record TrainChoice(int Coaches = 0, bool? Diesel = null);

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

    /// <param name="drive">Called with the id and the name of a route.</param>
    /// <param name="edit">The same for a route that is to be edited.</param>
    public Menu(Library library, Action<string, string> drive, Action<string, string> edit, string message)
    {
        _library = library;
        _routes = new RoutesPage(library, drive, edit, page => Show(page switch { "downloads" => _downloads!, "scenery" => _scenery!, "settings" => _settings!, _ => _creator! }), message);
        _downloads = new DownloadsPage(library, () => Show(_routes), () => Show(_creator!), ReadOverview);
        _creator = new CreatorPage(library, () => Show(_routes), drive);
        _scenery = new SceneryPage(library, () => Show(_routes));
        _settings = new SettingsPage(library, () => Show(_routes));
    }

    public override void _Ready()
    {
        foreach (var page in new Page[] { _routes, _downloads, _creator, _scenery, _settings }) AddChild(page);
        Show(_routes);
        if (_overview is null) ReadOverview();
        else _downloads.Overview = _overview;
    }

    private void Show(Page page)
    {
        foreach (var other in new Page[] { _routes, _downloads, _creator, _scenery, _settings })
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
    /// <summary>Kept for the next visit.</summary>
    public static TrainChoice Train { get; set; } = new();

    private VBoxContainer _list = null!;

    protected override void Fill()
    {
        Column.AddChild(new Label { Text = "Routes" });
        if (message.Length > 0) Column.AddChild(Text(message));
        _list = AddList();

        Column.AddChild(new HSeparator());
        var locomotive = new OptionButton { FocusMode = FocusModeEnum.None, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        foreach (var name in new[] { "Locomotive to suit the line", "Electric locomotive", "Diesel locomotive" }) locomotive.AddItem(name);
        locomotive.Selected = Train.Diesel switch { null => 0, false => 1, true => 2 };
        locomotive.ItemSelected += i => Train = Train with { Diesel = i switch { 1 => false, 2 => true, _ => null } };
        var coaches = new OptionButton { FocusMode = FocusModeEnum.None };
        for (var i = 0; i <= 8; i++) coaches.AddItem(i switch { 0 => "no coaches", 1 => "1 coach", _ => $"{i} coaches" });
        coaches.Selected = Train.Coaches;
        coaches.ItemSelected += i => Train = Train with { Coaches = (int)i };
        var train = new HBoxContainer();
        train.AddChild(locomotive);
        train.AddChild(coaches);
        Column.AddChild(train);

        Column.AddChild(new HSeparator());
        Column.AddChild(Button("Downloads", () => goTo("downloads")));
        Column.AddChild(Button("Route Creator", () => goTo("creator")));
        Column.AddChild(Button("Scenery", () => goTo("scenery")));
        Column.AddChild(Button("Settings", () => goTo("settings")));
        Column.AddChild(Button("Quit", () => GetTree().Quit()));
        Map.Style = section => new RailMap.Look(Downloaded, 4);
    }

    public override void Open()
    {
        Clear(_list);
        foreach (var route in Library.List())
        {
            var start = Button($"{route.Name}\n{route.Details}", () => drive(route.Id, route.Name));
            var change = Button("Edit", () => edit(route.Id, route.Name));
            _list.AddChild(Row(start, change, DeleteButton("Delete", () =>
            {
                Library.Routes.Delete(route.Id);
                Open();
            })));
        }
        if (_list.GetChildCount() == 0)
            _list.AddChild(Text("There are no routes on this computer yet. Open \"Downloads\" and choose the part of the railway that you want to drive on. "
                + "The \"Route Creator\" then makes a route from it."));

        var network = Library.Sections.Network();
        Map.Show(network);
        Map.LookAt(network.Sections.SelectMany(s => s.Points));
    }
}
