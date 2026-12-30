using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Weltgleis.Core.Network;

namespace Weltgleis.Game;

/// <summary>
/// The game: shows the main menu, opens routes behind a loading screen and lets the player drive. Options after
/// "--" skip the menu: --route ID, --test-track. Others: --coaches N, --diesel, --electric, --lan, --port N,
/// --screenshots DIR, --check (quits as soon as the route is open).
/// </summary>
public partial class Main : Node
{
    /// <summary>The route that is open. Its picture stays when the drive starts again from the beginning.</summary>
    /// <param name="Graph">Null on the test track.</param>
    private sealed record Session(TrackGraph? Graph, NetworkView? View);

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
            if (_library.Contains(route)) _ = Open(route, route);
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
        Show(new Menu(_library, (id, name) => _ = Open(id, name), message));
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
    private async Task Open(string? id, string name)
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
                _session = new Session(null, null);
            }
            else
            {
                var (graph, plan) = await Task.Run(() =>
                {
                    var (graph, terrain, scenery) = _library.Read(id, p => screen.Report(0.4 * p));
                    screen.Report(0.4);
                    var line = RouteLine.Between(graph);
                    var start = line.PoseAt(line.Origin);
                    return (graph, NetworkView.Prepare(graph, terrain, scenery, new Point(start.X, start.Z), p => screen.Report(0.4 + 0.3 * p)));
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
                _session = new Session(graph, view);
            }
            await NextFrame();
            StartDrive(RoutesPage.Train);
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

    private SignalAwaiter NextFrame() => ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

    /// <summary>A train changed on the way is for this route only, because the next one may have no overhead line.</summary>
    private void StartDrive(TrainChoice train) => Show(new Drive(_session!.Graph, _session.View?.Platforms ?? [], train, new Drive.Actions(
        // Deferred, because the drive that asks for this goes away.
        Restart: other => Callable.From(() => StartDrive(other)).CallDeferred(),
        Leave: () => Callable.From(() => ShowMenu("")).CallDeferred())));
}
