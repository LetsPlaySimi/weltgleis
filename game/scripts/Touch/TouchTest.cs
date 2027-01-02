using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Weltgleis.Core.Variables;
using Weltgleis.Game.Trains;

namespace Weltgleis.Game.Touch;

/// <summary>
/// "--touch-test DIR": operates the game with made-up fingers, from the main menu through a drive and back, saves pictures and says what
/// did not work. Needs a route, and downloads the first vehicle with a cab if there is none. The exit code is the number of failures.
/// </summary>
public partial class TouchTest(string directory) : Node
{
    private int _checks, _failures;

    public override async void _Ready()
    {
        try
        {
            await Run();
        }
        catch (Exception e)
        {
            (_checks, _failures) = (_checks + 1, _failures + 1);
            GD.PushError($"Touch test: {e}");
            await Save("failed");
        }
        GD.Print($"Touch test: {_checks - _failures} of {_checks} checks passed.");
        GetTree().Quit(_failures);
    }

    private async Task Run()
    {
        await Until("the main menu is there", () => FindButton("Play") is not null);
        await Seconds(1);
        await Save("01-menu");

        await Tap("Train Downloads");
        await Until("the list of vehicles is there", () => !Job.IsBusy && FindButton("Menu") is not null, 180);
        if (FindButton("Download") is { } download)
        {
            // The list has a picture of each. The first locomotive with a cab stands at the top.
            await Tap(Centre(download));
            await Until("a vehicle has been downloaded", () => !Job.IsBusy, 300);
        }
        await Save("02-vehicles");
        var list = Nodes<ScrollContainer>().First(s => s.IsVisibleInTree());
        var card = Nodes<PanelContainer>().First(p => p.IsVisibleInTree() && list.IsAncestorOf(p));
        Check("a finger scrolls the list from a card", await Scrolls(list, card));
        list.ScrollVertical = 0;
        await Seconds(0.2);
        var inList = Nodes<Button>().First(b => b.IsVisibleInTree() && list.IsAncestorOf(b));
        var said = inList.Text;
        Check("a finger scrolls the list from a button, and does not press it", await Scrolls(list, inList) && IsInstanceValid(inList) && inList.Text == said);
        await Tap("Menu");

        await Tap("Play");
        await Seconds(0.5);
        var route = Nodes<Button>().First(b => b.IsVisibleInTree() && b.Text.Contains(" km"));
        await Tap(Centre(route));
        // The buttons below the map are new for the chosen route; a moment later they are in their place.
        await Seconds(0.3);
        await Tap("Choose your train");
        await Until("the page of the train is there", () => FindButton("Empty the track") is not null);
        await Seconds(1);
        await Tap("Empty the track");
        var strip = Nodes<TrainStrip>().First();
        Check("the track is empty", strip.Train.Count == 0);
        var catalogue = Nodes<VehicleCard>().First(c => c.IsVisibleInTree());
        var shelf = Nodes<ScrollContainer>().First(s => s.IsAncestorOf(catalogue));
        Check("a finger scrolls the catalogue, and adds nothing", await Scrolls(shelf, catalogue) && strip.Train.Count == 0);
        shelf.ScrollVertical = 0;
        await Tap("Locomotives");
        await Tap(Centre(Nodes<VehicleCard>().First(c => c.IsVisibleInTree() && c.HasModel)));
        await Tap("All");
        Check("a tap adds a locomotive", strip.Train.Count == 1);
        await Tap("Coaches");
        if (Nodes<VehicleCard>().FirstOrDefault(c => c.IsVisibleInTree()) is { } coach)
        {
            await Tap(Centre(coach));
            await Tap(Centre(coach));
            Check("two taps add two coaches", strip.Train.Count == 3);
            var last = strip.Train[2];
            // The track is scrolled to the left at first, so the last vehicle may reach beyond the part in view.
            var on = strip.CentreOf(2);
            await Tap(on with { X = Math.Min(on.X, strip.GetParent<Control>().GetGlobalRect().End.X - 60) });
            await Tap("Move forward");
            Check("the chosen vehicle moves forward", ReferenceEquals(strip.Train[1], last));
        }
        await Save("03-train");
        await Tap("Drive");

        await Until("the drive has begun", () => Nodes<Drive>().Any(), 300);
        await Seconds(2);
        var drive = Nodes<Drive>().First();
        double Value(string name) => drive.Registry[name].Value;
        var camera = GetViewport().GetCamera3D();
        await Save("04-outside");

        var before = camera.GlobalPosition;
        await Swipe(0, At(0.5f, 0.45f), At(0.6f, 0.45f), 0.4);
        Check("a finger turns the view", camera.GlobalPosition.DistanceTo(before) > 1);
        before = camera.GlobalPosition;
        await Pinch(At(0.5f, 0.45f), 200, 80);
        Check("two fingers change the distance", camera.GlobalPosition.DistanceTo(before) > 1);

        await Tap(DeskPlace("Camera"));
        await Seconds(0.7);
        Check("the camera is in the cab", drive.IsInCab);
        await Save("05-cab");
        var facing = camera.GlobalBasis;
        await Pinch(At(0.5f, 0.3f), 60, 110);
        Check("two fingers look closer in the cab", camera.Fov < 69);
        await Pinch(At(0.5f, 0.3f), 160, 60);

        if (drive.PlaceOf("cab.key") is not null)
        {
            // Some cabs have a lock into which the key is put first.
            if (drive.PlaceOf("cab.key", press: true) is not null) await TapControl(drive, "cab.key", press: true);
            for (var i = 0; i < 3 && Value("cab.key") < 2; i++) await TapControl(drive, "cab.key");
            Check("the key in the cab is turned on", Value("cab.key") == 2);
            await Save("06-key");
        }
        if (drive.PlaceOf("cab.parking_brake") is not null && Value("cab.parking_brake") != 0) await TapControl(drive, "cab.parking_brake");
        // A lever, or buttons of which the first is for forwards.
        if (drive.PlaceOf("cab.reverser") is not null) await MoveControl(drive, "cab.reverser", 1);
        else await TapControl(drive, "cab.reverser", press: true);
        Check("the direction in the cab is forwards", Value("cab.reverser") == 1);
        await MoveControl(drive, "cab.combined_lever", 0.4);
        Check("the power lever in the cab gives traction", Value("cab.combined_lever") > 0.2);
        await Save("07-levers");
        await MoveControl(drive, "cab.combined_lever", 0);

        if (drive.PlaceOf("Timetable") is not null)
        {
            await TapControl(drive, "Timetable");
            Check("a tap on the tablet opens the timetable", drive.IsTimetableOpen);
            await Save("08-timetable");
            await Tap("Continue");
            Check("and the drive goes on", !drive.IsTimetableOpen);
        }

        await Tap(DeskPlace("Desk"));
        if (Value("cab.parking_brake") != 0) await Tap(DeskPlace("Park brake"));
        Check("the parking brake is released", Value("cab.parking_brake") == 0);
        await Seconds(0.3);
        // One finger pushes the lever, and while it holds it another looks around.
        drive.Registry["cab.combined_lever"].TryWrite(0);
        var power = DeskPlace("Power");
        Down(0, power);
        await Move(0, power, power - new Vector2(0, 110), 0.4);
        facing = camera.GlobalBasis;
        await Swipe(1, At(0.5f, 0.3f), At(0.62f, 0.3f), 0.4);
        Check("another finger looks around meanwhile", facing.Z.AngleTo(camera.GlobalBasis.Z) > 0.05f);
        await Move(0, power - new Vector2(0, 110), power - new Vector2(0, 200), 0.3);
        Check("the first finger still holds the lever", Value("cab.combined_lever") > 0.8);
        await Save("08-desk");
        Up(0, power - new Vector2(0, 200));
        await Swipe(1, At(0.62f, 0.3f), At(0.5f, 0.3f), 0.4);
        await Until("the train moves", () => Value("loco.speed_kmh") > 5, 60);
        await Tap(DeskPlace("Camera"));
        await Seconds(1);
        await Save("09-driving");
        SayMemory("while driving");
        if (drive.HasProtection)
        {
            Down(0, DeskPlace("Sifa"));
            await Seconds(0.2);
            var held = Value("cab.sifa.pedal");
            Up(0, DeskPlace("Sifa"));
            await Seconds(0.2);
            Check("the button of the Sifa works as long as it is held", held == 1 && Value("cab.sifa.pedal") == 0);
        }

        await Swipe(0, DeskPlace("Power"), DeskPlace("Power") + new Vector2(0, 260), 0.3);
        Check("the lever goes to the electric brake", Value("cab.combined_lever") < -0.5);
        await Swipe(0, DeskPlace("Train brake"), DeskPlace("Train brake") - new Vector2(0, 60), 0.3);
        Check("the train brake is applied", Value("cab.brake_lever") is > 0.3 and <= 1);
        await Until("the train stops", () => Value("loco.speed_kmh") == 0, 90);

        await Tap(DeskPlace("Map"));
        await Seconds(0.5);
        var map = Nodes<MapView>().First();
        Check("the map is open", map.Visible);
        await Pinch(At(0.5f, 0.5f), 80, 160);
        await Swipe(0, At(0.5f, 0.5f), At(0.4f, 0.6f), 0.3);
        await Save("10-map");
        await Tap("Close");
        Check("the map is closed", !map.Visible);

        await Tap(DeskPlace("Menu"));
        await Seconds(0.3);
        await Save("11-pause");
        await Tap("Main menu");
        await Until("the main menu is back", () => FindButton("Play") is not null, 30);
        await Tap("Settings");
        await Seconds(0.5);
        await Save("12-settings");
    }

    // ---- Checking

    private void Check(string what, bool good)
    {
        _checks++;
        if (!good) _failures++;
        GD.Print($"Touch test: {(good ? "ok    " : "FAILED")} {what}");
    }

    /// <summary>Whether a list moves when a finger goes up that began on something in it. A list that is short enough need not.</summary>
    private async Task<bool> Scrolls(ScrollContainer list, Control from)
    {
        await Swipe(0, Centre(from), Centre(from) - new Vector2(0, 150), 0.4);
        await Seconds(0.5);
        return list.ScrollVertical > 0 || list.GetVScrollBar().MaxValue <= list.Size.Y;
    }

    private static void SayMemory(string when) => GD.Print($"Memory {when}: {OS.GetStaticMemoryUsage() >> 20} MiB in Godot, {GC.GetTotalMemory(false) >> 20} MiB in C#, {RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.VideoMemUsed) >> 20} MiB for graphics, of these {RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TextureMemUsed) >> 20} MiB of textures.");

    private async Task Until(string what, Func<bool> done, double seconds = 20)
    {
        var end = Time.GetTicksMsec() + seconds * 1000;
        while (!done() && Time.GetTicksMsec() < end) await Frame();
        Check(what, done());
        if (!done()) throw new TimeoutException(what);
        await Frame();
    }

    private async Task Save(string name)
    {
        if (DisplayServer.GetName() == "headless") return; // nothing is drawn
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        GetViewport().GetTexture().GetImage().SavePng($"{directory}/{name}.png");
    }

    // ---- Finding

    private IEnumerable<T> Nodes<T>() where T : Node
    {
        static IEnumerable<Node> Below(Node node) => node.GetChildren().SelectMany(c => Below(c).Prepend(c));
        return Below(GetTree().Root).OfType<T>();
    }

    private Button? FindButton(string text) => Nodes<Button>().FirstOrDefault(b => b.IsVisibleInTree() && !b.Disabled && b.Text == text);
    private static Vector2 Centre(Control control) => control.GetGlobalRect().GetCenter();
    private Vector2 At(float x, float y) => GetViewport().GetVisibleRect().Size * new Vector2(x, y);
    // The distances of the cab are for a screen 820 units high; the one that the game is on now may be larger.
    private float Unit => GetViewport().GetVisibleRect().Size.Y / 820;
    private Vector2 DeskPlace(string part) => Nodes<DrivingDesk>().First().PlaceOf(part);

    // ---- Fingers

    private async Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    private async Task Seconds(double seconds) => await ToSignal(GetTree().CreateTimer(seconds), SceneTreeTimer.SignalName.Timeout);

    // Events of the system come in pixels of the window.
    private Vector2 Pixels(Vector2 place) => GetWindow().GetFinalTransform() * place;
    private void Down(int finger, Vector2 at) => Input.ParseInputEvent(new InputEventScreenTouch { Index = finger, Position = Pixels(at), Pressed = true });
    private void Up(int finger, Vector2 at) => Input.ParseInputEvent(new InputEventScreenTouch { Index = finger, Position = Pixels(at), Pressed = false });

    private async Task Move(int finger, Vector2 from, Vector2 to, double seconds)
    {
        var steps = Math.Max(4, (int)(seconds * 30));
        var last = from;
        for (var i = 1; i <= steps; i++)
        {
            var place = from.Lerp(to, (float)i / steps);
            Input.ParseInputEvent(new InputEventScreenDrag { Index = finger, Position = Pixels(place), Relative = GetWindow().GetFinalTransform().BasisXform(place - last) });
            last = place;
            await Seconds(seconds / steps);
        }
    }

    private async Task Swipe(int finger, Vector2 from, Vector2 to, double seconds)
    {
        Down(finger, from);
        await Frame();
        await Move(finger, from, to, seconds);
        Up(finger, to);
        await Frame();
        await Frame();
    }

    private async Task Pinch(Vector2 centre, float from, float to)
    {
        var (a, b) = (new Vector2(from, 0), new Vector2(to, 0));
        Down(0, centre - a);
        Down(1, centre + a);
        await Frame();
        await Task.WhenAll(Move(0, centre - a, centre - b, 0.4), Move(1, centre + a, centre + b, 0.4));
        Up(0, centre - b);
        Up(1, centre + b);
        await Frame();
        await Frame();
    }

    private async Task Tap(Vector2 at)
    {
        Down(0, at);
        await Seconds(0.08);
        Up(0, at);
        await Seconds(0.25);
    }

    private async Task Tap(string button)
    {
        if (FindButton(button) is not { } found) throw new InvalidOperationException($"There is no button \"{button}\".");
        await Tap(Centre(found));
    }

    /// <summary>Looks around with a finger until a control in the cab is well in view.</summary>
    private async Task<Vector2> LookAt(Drive drive, string variable, bool press = false)
    {
        for (var i = 0; i < 12; i++)
        {
            var (place, centre) = (drive.PlaceOf(variable, press)!.Value, At(0.5f, 0.55f));
            var off = (place - centre).Abs() / Unit;
            if (off is { X: < 260, Y: < 170 }) return place;
            // Up at the window there is nothing that a finger could take hold of by mistake.
            var way = (centre - place).LimitLength(180 * Unit);
            await Swipe(2, At(0.5f, 0.3f), At(0.5f, 0.3f) + way, 0.25);
            await Frame();
        }
        return drive.PlaceOf(variable, press)!.Value;
    }

    private async Task TapControl(Drive drive, string variable, bool press = false)
    {
        await Tap(await LookAt(drive, variable, press));
        await Seconds(0.2);
    }

    /// <summary>Pushes a lever with a finger, whichever way it has to go on the screen.</summary>
    private async Task MoveControl(Drive drive, string variable, double target)
    {
        double Value() => drive.Registry[variable].Value;
        if (drive.PlaceOf(variable) is null) return;
        var place = await LookAt(drive, variable);
        if (Math.Abs(Value() - target) < 0.05) return;
        Down(0, place);
        await Frame();
        var at = place;
        foreach (var way in new[] { Vector2.Up, Vector2.Down, Vector2.Left, Vector2.Right })
        {
            var from = Value();
            for (var i = 0; i < 40 && Math.Abs(Value() - target) > 0.04; i++)
            {
                await Move(0, at, at + way * 8 * Unit, 0.05);
                at += way * 8 * Unit;
                if (i > 6 && Math.Abs(Value() - target) >= Math.Abs(from - target)) break;
            }
            if (Math.Abs(Value() - target) <= 0.04) break;
        }
        Up(0, at);
        await Seconds(0.2);
    }
}
