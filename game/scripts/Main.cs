using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using Weltgleis.Core.Network;
using Weltgleis.Core.Vehicles;
using Weltgleis.Geo;
using Weltgleis.Geo.Packs;
using Weltgleis.Game.Sound;
using Weltgleis.Game.Style;
using Weltgleis.Game.Touch;
using Weltgleis.Game.Trains;

namespace Weltgleis.Game;

/// <summary>
/// The game: shows the main menu, opens routes behind a loading screen and lets the player drive. Options after
/// "--" skip the menu: --route ID (with --edit in the editor). It takes the train of the last time,
/// or a test train with --coaches N, --diesel or --electric. Others: --lan, --port N, --screenshots DIR, --graphics LEVEL (simple, low, medium, high, ultra, cinematic or a file, for this start only),
/// --wear X (the state of all vehicles, from 0 for new to 1 for neglected), --vehicles DIR (vehicles to work on, instead of my-vehicles in the user folder), --take-pictures (of them, then quits),
/// --showcase (see <see cref="Models.Showcase"/>), --touch (the mouse is a finger, see <see cref="TouchMode"/>), --touch-test DIR (see <see cref="TouchTest"/>), --views LIST (see <see cref="ViewTour"/>), --program LIST (see <see cref="DriveProgram"/>), --no-sound, --check (quits as soon as the route is open).
/// </summary>
public partial class Main : Node
{
    private const int StepTime = 25; // ms of building between two frames of the loading screen

    private readonly Library _library = new();
    private Node? _shown;
    // The route that is open. Its picture stays when the drive starts again from the beginning.
    private NetworkView? _view;
    private string _name = "";
    // Null takes a test train that suits the line.
    private IReadOnlyList<Carriage>? _train;
    private bool _opening;

    public override void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        Design.Apply();
        TouchMode.SetUp(GetWindow());
        Graphics.Apply(GetViewport());
        Volumes.SetUp();
        if (ViewTour.IsStill) Engine.TimeScale = 0;
        GD.Print("Weltgleis started."); // the export check in CI looks for this line
        if (Option("--touch-test") is { } pictures) AddChild(new TouchTest(pictures));
        if (args.Contains("--bake-trees")) _ = BakeTrees();
        else if (args.Contains("--take-pictures")) _ = TakePictures();
        else if (args.Contains("--showcase")) Show(new Models.Showcase());
        else if (Option("--route") is { } route)
        {
            var last = _library.Find(_library.Trains.Plan);
            var test = new[] { "--coaches", "--diesel", "--electric" }.Any(args.Contains);
            if (!test && new Consist(last.Select(c => c.Coupled).ToArray()).Problem is null) _train = last;
            if (_library.Contains(route)) _ = Open(route, route, args.Contains("--edit") ? Start(route) : null);
            else ShowMenu($"There is no route {route}.");
        }
        else
        {
            _library.UpdateTrains();
            ShowMenu("");
        }
    }

    // Static fields would keep them until after the engine has gone.
    public override void _ExitTree()
    {
        // First of all: what still reads models holds on to them.
        Background.Finish();
        _library.TrainUpdate?.Finish();
        _library.Models.Clear();
        Graphics.Forget();
        Design.Forget();
        Volumes.Forget();
    }

    /// <summary>Takes the missing pictures of own vehicles, as the train builder does.</summary>
    private async Task TakePictures()
    {
        foreach (var carriage in Trains.SidePictures.Missing(_library.Stock()))
        {
            GD.Print($"Taking pictures: {carriage.Name}");
            await Trains.SidePictures.Take(this, carriage);
        }
        GetTree().Quit();
    }

    private async Task BakeTrees()
    {
        await Models.TreeModel.Bake(this);
        GetTree().Quit();
    }

    /// <summary>The value after an option on the command line.</summary>
    public static string? Option(string name)
    {
        var args = OS.GetCmdlineUserArgs();
        return Array.IndexOf(args, name) is var i and >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    private void Show(Node? node)
    {
        _shown?.Free();
        _shown = node;
        if (node is not null) AddChild(node);
    }

    private void ShowMenu(string message, bool settings = false)
    {
        CloseRoute();
        Show(new Menu(_library, (id, name, train) =>
        {
            _train = train;
            _ = Open(id, name);
        }, (id, name, along) => _ = Open(id, name, along), message,
            // Not in the middle of the click, because the menu that it came from goes away.
            () => Callable.From(() => ShowMenu("", settings: true)).CallDeferred(), settings));
    }

    private void CloseRoute()
    {
        _view?.Stop();
        _view?.QueueFree();
        _view = null;
    }

    /// <summary>Opens a route and starts to drive or to edit.</summary>
    /// <param name="editAt">The place on the line to edit at, or null to drive.</param>
    private async Task Open(string id, string name, double? editAt = null)
    {
        if (_opening) return;
        _opening = true;
        // Not in the middle of the click that led here, because the menu goes away.
        await NextFrame();
        CloseRoute();
        var screen = new LoadingScreen(name, _train is { Count: > 0 } ? _library.Pictures.Of(_train[0]) : null);
        Show(screen);
        // The old route is gone only at the end of the frame, and must not share the video memory with the new one.
        await NextFrame();
        Graphics.Collect();
        void Report(double progress)
        {
            Background.Ending.ThrowIfCancellationRequested();
            screen.Report(progress);
        }

        var view = new NetworkView();
        try
        {
            await FinishUpdate(screen);
            var network = await Task.Run(() => _library.LoadNetwork(id));
            screen.Stops = network.Stops;
            await FetchPacks(network, screen);
            var plan = await Background.Run(() =>
            {
                var world = _library.Read(id, network, p => Report(0.05 + 0.35 * p));
                Report(0.4);
                var line = RouteLine.Between(world.Graph);
                var start = line.PoseAt(editAt ?? line.Origin);
                return NetworkView.Prepare(world, new Point(start.X, start.Z), p => Report(0.4 + 0.3 * p));
            });
            AddChild(view);
            var clock = Stopwatch.StartNew();
            foreach (var part in view.Build(plan))
            {
                screen.Report(0.7 + 0.3 * part);
                if (clock.ElapsedMilliseconds < StepTime) continue;
                await NextFrame();
                clock.Restart();
            }
            (_view, _name) = (view, name);
            await NextFrame();
            if (editAt is not null) StartEditor(null, editAt);
            else await StartDrive();
            if (OS.GetCmdlineUserArgs().Contains("--check"))
            {
                for (var i = 0; i < 10; i++) await NextFrame();
                GD.Print($"Route opened: {name}.");
                GetTree().Quit();
            }
        }
        catch (OperationCanceledException) when (Background.Ending.IsCancellationRequested)
        {
            // The game ends, and nothing is to be shown any more.
        }
        catch (Exception e)
        {
            GD.PushWarning($"Cannot open {name}: {e}");
            if (IsInstanceValid(view)) view.QueueFree();
            ShowMenu($"{name} cannot be opened: {e.Message}");
        }
        finally
        {
            _opening = false;
        }
    }

    private double Start(string id) => RouteLine.Between(new TrackGraph(_library.LoadNetwork(id))).Origin;

    /// <summary>Downloads what others have built along the route. Whatever goes wrong, the route opens without it.</summary>
    private async Task FetchPacks(NetworkData network, LoadingScreen screen)
    {
        using var cancel = new CancellationTokenSource(OS.GetCmdlineUserArgs().Contains("--check") ? TimeSpan.FromSeconds(30) : TimeSpan.FromMinutes(10));
        screen.Skipped += cancel.Cancel;
        screen.Say("Looking for scenery", canSkip: true);
        try
        {
            var news = await Task.Run(() => _library.FetchPacksAsync(PackStore.LineOf(network), new Reporter(p => screen.Say(p.Stage, canSkip: true)), cancel.Token));
            if (news.Length > 0) GD.Print(news);
        }
        catch (Exception e) when (e is DownloadException or OperationCanceledException or System.IO.IOException or UnauthorizedAccessException)
        {
            GD.PushWarning($"Scenery: {e.Message}");
        }
        finally
        {
            screen.Skipped -= cancel.Cancel;
            screen.Say("", canSkip: false);
        }
    }

    /// <summary>Waits until the vehicles are up to date, because nothing may read them while they are replaced. Then takes the new ones.</summary>
    private async Task FinishUpdate(LoadingScreen screen)
    {
        if (_library.TrainUpdate is { IsRunning: true } update)
        {
            screen.Skipped += update.Cancel;
            while (update.IsRunning)
            {
                screen.Say($"Bringing your vehicles up to date: {update.Progress.Stage}", canSkip: true);
                await NextFrame();
            }
            screen.Skipped -= update.Cancel;
            screen.Say("", canSkip: false);
        }
        if (_train is not { } old) return;
        // The train was put together from what was there before. One may even be gone from the list.
        var renewed = await Background.Run(() => _library.Find(old.Select(c => c.Planned).ToArray()));
        _train = new Consist(renewed.Select(c => c.Coupled).ToArray()).Problem is null ? renewed : null;
    }

    private sealed class Reporter(Action<BuildProgress> report) : IProgress<BuildProgress>
    {
        public void Report(BuildProgress value) => report(value);
    }

    /// <param name="at">Where the camera starts, or null to start at a place on the line.</param>
    /// <param name="along">That place, or null for the first station.</param>
    private void StartEditor(Transform3D? at, double? along = null)
    {
        var view = _view!;
        if (at is null)
        {
            var line = RouteLine.Between(view.World.Graph);
            var pose = Draw.ToTransform(line.PoseAt(along ?? line.Origin));
            at = pose.TranslatedLocal(new Vector3(18, 14, 35));
        }
        Show(new Editor(view, _library, at.Value.Origin, at.Value.Basis.GetEuler().Y, new Editor.Actions(
            Drive: () => Callable.From(() => { _ = StartDrive(); }).CallDeferred(),
            Leave: () => Callable.From(() => ShowMenu("")).CallDeferred())));
    }

    private SignalAwaiter NextFrame() => ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

    private async Task StartDrive()
    {
        var graph = _view!.World.Graph;
        var args = OS.GetCmdlineUserArgs();
        var train = _train ?? _library.TestTrain(
            args.Contains("--diesel") || !args.Contains("--electric") && !RouteLine.Between(graph).HasCatenary(),
            int.TryParse(Option("--coaches"), out var coaches) ? Math.Clamp(coaches, 0, 8) : 0);
        if (!_library.Models.Has(train))
        {
            var screen = new LoadingScreen(_name, _library.Pictures.Of(train[0])) { Stops = graph.Data.Stops };
            Show(screen);
            screen.Say("Getting the train ready", canSkip: false);
            await Background.Run(() => _library.Models.Prepare(train, Background.Ending));
        }
        Show(new Drive(_view, train, _library.Models, _library.Sounds, _library.Service, new Drive.Actions(
            // Deferred, because the drive that asks for this goes away.
            Restart: () => Callable.From(() => { _ = StartDrive(); }).CallDeferred(),
            ChangeTrain: () => Callable.From(ChangeTrain).CallDeferred(),
            Leave: () => Callable.From(() => ShowMenu("")).CallDeferred(),
            Edit: at => Callable.From(() => StartEditor(at)).CallDeferred())));
    }

    /// <summary>Puts another train together for the route that is open.</summary>
    private void ChangeTrain()
    {
        var graph = _view!.World.Graph;
        void Drive() => Callable.From(() => { _ = StartDrive(); }).CallDeferred();
        var page = new TrainPage(_library, Drive, train =>
        {
            _train = train;
            Drive();
        }, more: null);
        var layer = new CanvasLayer();
        var backdrop = new Backdrop();
        layer.AddChild(backdrop);
        layer.AddChild(page);
        Show(layer);
        backdrop.Dim(page: true);
        page.Open();
        page.SetRoute(_name, () => RouteLine.Between(graph).HasCatenary());
    }
}
