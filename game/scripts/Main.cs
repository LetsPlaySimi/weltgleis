using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using System.Threading;
using Weltgleis.Core.Network;
using Weltgleis.Geo;
using Weltgleis.Geo.Packs;

namespace Weltgleis.Game;

/// <summary>
/// The game: shows the main menu, opens routes behind a loading screen and lets the player drive. Options after
/// "--" skip the menu: --route ID (with --edit in the editor), --test-track. Others: --coaches N, --diesel, --electric, --lan, --port N,
/// --screenshots DIR, --check (quits as soon as the route is open).
/// </summary>
public partial class Main : Node
{
    /// <summary>The route that is open. Its picture stays when the drive starts again from the beginning.</summary>
    /// <param name="View">Null on the test track.</param>
    private sealed record Session(NetworkView? View);

    private const int StepTime = 25; // ms of building between two frames of the loading screen

    private readonly Library _library = new();
    private Node? _shown;
    private Session? _session;
    private bool _opening;

    public override void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        if (int.TryParse(Option("--coaches"), out var coaches)) RoutesPage.Train = RoutesPage.Train with { Coaches = Math.Clamp(coaches, 0, 8) };
        if (args.Contains("--diesel")) RoutesPage.Train = RoutesPage.Train with { Diesel = true };
        if (args.Contains("--electric")) RoutesPage.Train = RoutesPage.Train with { Diesel = false };

        GD.Print("Weltgleis started."); // the export check in CI looks for this line
        if (args.Contains("--test-track")) _ = Open(null, "the test track");
        else if (Option("--route") is { } route)
        {
            if (_library.Contains(route)) _ = Open(route, route, args.Contains("--edit"));
            else ShowMenu($"There is no route {route}.");
        }
        else ShowMenu("");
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

    private void ShowMenu(string message)
    {
        CloseSession();
        Show(new Menu(_library, (id, name) => _ = Open(id, name), (id, name) => _ = Open(id, name, edit: true), message));
    }

    private void CloseSession()
    {
        if (_session?.View is { } view)
        {
            view.Stop();
            view.QueueFree();
        }
        _session = null;
    }

    /// <summary>Opens a route, or the test track, and starts to drive.</summary>
    private async Task Open(string? id, string name, bool edit = false)
    {
        if (_opening) return;
        _opening = true;
        // Not in the middle of the click that led here, because the menu goes away.
        await NextFrame();
        CloseSession();
        var screen = new LoadingScreen(name);
        Show(screen);
        var view = new NetworkView();
        try
        {
            if (id is null)
            {
                view.Free();
                _session = new Session(null);
            }
            else
            {
                var network = await Task.Run(() => _library.LoadNetwork(id));
                await FetchPacks(network, screen);
                var plan = await Task.Run(() =>
                {
                    var world = _library.Read(id, network, p => screen.Report(0.05 + 0.35 * p));
                    screen.Report(0.4);
                    var line = RouteLine.Between(world.Graph);
                    var start = line.PoseAt(line.Origin);
                    return NetworkView.Prepare(world, new Point(start.X, start.Z), p => screen.Report(0.4 + 0.3 * p));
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
                _session = new Session(view);
            }
            await NextFrame();
            if (edit && _session.View is not null) StartEditor(null);
            else StartDrive(RoutesPage.Train);
            if (OS.GetCmdlineUserArgs().Contains("--check"))
            {
                for (var i = 0; i < 10; i++) await NextFrame();
                GD.Print($"Route opened: {name}.");
                GetTree().Quit();
            }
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

    private sealed class Reporter(Action<BuildProgress> report) : IProgress<BuildProgress>
    {
        public void Report(BuildProgress value) => report(value);
    }

    /// <param name="at">Where the camera starts, or null for the first station.</param>
    private void StartEditor(Transform3D? at)
    {
        var view = _session!.View!;
        if (at is null)
        {
            var line = RouteLine.Between(view.World.Graph);
            var pose = Draw.ToTransform(line.PoseAt(line.Origin));
            at = pose.TranslatedLocal(new Vector3(18, 14, 35));
        }
        Show(new Editor(view, _library, at.Value.Origin, at.Value.Basis.GetEuler().Y, new Editor.Actions(
            Drive: () => Callable.From(() => StartDrive(RoutesPage.Train)).CallDeferred(),
            Leave: () => Callable.From(() => ShowMenu("")).CallDeferred())));
    }

    private SignalAwaiter NextFrame() => ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

    /// <summary>A train changed on the way is for this route only, because the next one may have no overhead line.</summary>
    private void StartDrive(TrainChoice train) => Show(new Drive(_session!.View?.World.Graph, _session.View?.Platforms ?? [], train, new Drive.Actions(
        // Deferred, because the drive that asks for this goes away.
        Restart: other => Callable.From(() => StartDrive(other)).CallDeferred(),
        Leave: () => Callable.From(() => ShowMenu("")).CallDeferred(),
        Edit: _session.View is null ? null : at => Callable.From(() => StartEditor(at)).CallDeferred())));
}
