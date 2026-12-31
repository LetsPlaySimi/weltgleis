using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Weltgleis.Core.Simulation;
using Weltgleis.Core.Units;
using Weltgleis.Core.Vehicles;
using Weltgleis.Game.Touch;
using Weltgleis.Geo.Trains;

namespace Weltgleis.Game.Trains;

/// <summary>Puts a train together before a drive: the vehicles on this computer above, the train on its track below.</summary>
/// <param name="drive">Called with the finished train.</param>
/// <param name="more">Leads to the downloads, or null where that is not possible.</param>
public partial class TrainPage(Library library, Action back, Action<IReadOnlyList<Carriage>> drive, Action? more) : Page(library, "Your train", back, PageLayout.Wide)
{
    private const float CardScale = 7.5f; // pixels per metre

    private readonly TrainStrip _strip = new(library.Pictures);
    private readonly Label _route = Text(), _facts = Text(), _problem = Text(), _name = new() { SizeFlagsHorizontal = SizeFlags.ExpandFill };
    private readonly HFlowContainer _stock = new() { SizeFlagsHorizontal = SizeFlags.ExpandFill };
    private readonly OptionButton _livery = new() { FocusMode = FocusModeEnum.None };
    private readonly LineEdit _line = new() { PlaceholderText = "for example RE6", MaxLength = TrainService.LongestLine, CustomMinimumSize = new Vector2(150, 0) };
    private readonly LineEdit _destination = new() { PlaceholderText = "the last station", MaxLength = TrainService.LongestDestination, CustomMinimumSize = new Vector2(320, 0) };
    private readonly List<Button> _edits = [];
    private Button _drive = null!;
    private VehicleKind? _kind;
    private bool? _catenary;
    private int _visit, _lost;
    private Carriage? _put;

    protected override void Fill()
    {
        Column.AddChild(_route);

        var filter = new HBoxContainer();
        var group = new ButtonGroup();
        foreach (var (text, kind) in new (string, VehicleKind?)[] { ("All", null), ("Locomotives", VehicleKind.Locomotive), ("Coaches", VehicleKind.Coach), ("Wagons", VehicleKind.Wagon) })
        {
            var button = Button(text, () =>
            {
                _kind = kind;
                ShowStock();
            });
            (button.ToggleMode, button.ButtonGroup) = (true, group);
            button.SetPressedNoSignal(kind is null);
            filter.AddChild(button);
        }
        filter.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        if (more is not null) filter.AddChild(Button("Get more vehicles", more));
        Column.AddChild(filter);
        AddList().AddChild(_stock);
        Column.AddChild(new HSeparator());

        var choice = new HBoxContainer { CustomMinimumSize = new Vector2(0, 32) };
        choice.AddChild(_name);
        _livery.ItemSelected += i => _strip.Replace(_strip.ChosenCarriage! with { Livery = _strip.ChosenCarriage.Vehicle.Liveries[(int)i] });
        choice.AddChild(_livery);
        foreach (var (text, action) in new (string, Action)[]
                 {
                     ("Move forward", () => _strip.Move(-1)),
                     ("Move back", () => _strip.Move(1)),
                     ("Turn around", () => _strip.Replace(_strip.ChosenCarriage! with { Turned = !_strip.ChosenCarriage.Turned })),
                     ("Remove", _strip.Remove),
                 })
        {
            var button = Button(text, action);
            _edits.Add(button);
            choice.AddChild(button);
        }
        Column.AddChild(choice);

        Column.AddChild(new DirectionArrow());
        var scroll = new ScrollContainer { CustomMinimumSize = new Vector2(0, 150), VerticalScrollMode = ScrollContainer.ScrollMode.Disabled, ScrollDeadzone = TouchMode.IsOn ? 12 : 0 };
        scroll.AddChild(_strip);
        Column.AddChild(scroll);
        _strip.Changed += Refresh;

        var signs = new HBoxContainer { TooltipText = "Only some vehicles have signs that can show it." };
        signs.AddChild(new Label { Text = "Signs on the train:  Line" });
        signs.AddChild(_line);
        signs.AddChild(new Label { Text = "  Destination" });
        signs.AddChild(_destination);
        Column.AddChild(signs);

        Column.AddChild(_facts);
        _problem.AddThemeColorOverride("font_color", new Color(1, 0.7f, 0.25f));
        Column.AddChild(_problem);
        var end = new HBoxContainer();
        BackText = "Back";
        end.AddChild(Button("Empty the track", () => _strip.Show([])));
        end.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        _drive = Button("Drive", () =>
        {
            Library.Trains.Plan = _strip.Train.Select(c => c.Planned).ToArray();
            Library.Trains.Service = new(_line.Text, _destination.Text);
            drive(_strip.Train.ToArray());
        });
        _drive.CustomMinimumSize = new Vector2(200, 44);
        end.AddChild(_drive);
        Column.AddChild(end);
    }

    /// <summary>Says which route the train is for.</summary>
    /// <param name="hasCatenary">Whether it has an overhead line all the way. Runs in the background.</param>
    public async void SetRoute(string name, Func<bool> hasCatenary)
    {
        var visit = ++_visit;
        (_route.Text, _catenary) = ($"For {name}", null);
        try
        {
            var there = await Task.Run(hasCatenary);
            if (!IsInstanceValid(this) || visit != _visit) return;
            _catenary = there;
            // Without a train from last time there is one that suits the line.
            if (IsNodeReady() && _strip.Train.Count == 0) _strip.Show(Library.TestTrain(diesel: !there, coaches: 0));
            else if (IsNodeReady()) Refresh();
        }
        catch (Exception e)
        {
            // It only costs a hint. Whatever is wrong with the route is said when it is opened.
            GD.PushWarning($"{name}: {e.Message}");
        }
    }

    /// <summary>Called when the page appears: vehicles may have come or gone since.</summary>
    public override void Open()
    {
        ShowStock();
        var plan = _strip.Train.Count > 0 ? _strip.Train.Select(c => c.Planned).ToArray() : Library.Trains.Plan;
        var train = Library.Find(plan);
        _lost = plan.Count - train.Count;
        _strip.Show(_put is null ? train : With(train, _put));
        _put = null;
        (_line.Text, _destination.Text) = Library.Trains.Service;
        TakePictures(() =>
        {
            ShowStock();
            _strip.QueueRedraw();
        });
    }

    /// <summary>Puts a vehicle on the track the next time the page appears.</summary>
    public void Put(Carriage? carriage) => _put = carriage;

    /// <summary>A locomotive takes the place of the one in front; anything else is coupled at the end.</summary>
    private static IReadOnlyList<Carriage> With(IReadOnlyList<Carriage> train, Carriage carriage)
    {
        if (carriage.Vehicle.Info.Kind != VehicleKind.Locomotive) return [.. train, carriage];
        var rest = train.Count > 0 && train[0].Vehicle.Info.Kind == VehicleKind.Locomotive ? train.Skip(1) : train;
        return [carriage, .. rest];
    }

    private void ShowStock()
    {
        Clear(_stock);
        foreach (var vehicle in Library.Stock().Where(v => _kind is null || v.Info.Kind == _kind))
            foreach (var livery in vehicle.Liveries) _stock.AddChild(new VehicleCard(Library.Pictures, new Carriage(vehicle, livery), CardScale, _strip.Add));
        if (_stock.GetChildCount() == 0) _stock.AddChild(new Label { Text = "Nothing of this kind on this computer yet." });
    }

    private void Refresh()
    {
        var chosen = _strip.ChosenCarriage;
        _name.Text = chosen is null ? $"{TouchMode.Click} a vehicle of the train to change it." : $"{_strip.Chosen + 1}. {chosen.Name}{(chosen.Turned ? " (turned around)" : "")}";
        foreach (var button in _edits) button.Disabled = chosen is null;
        _livery.Visible = chosen is { Vehicle.Liveries.Count: > 1 };
        _livery.Clear();
        foreach (var livery in chosen?.Vehicle.Liveries ?? []) _livery.AddItem(livery.Info.Name);
        if (chosen is not null) _livery.Select(chosen.Vehicle.Liveries.ToList().FindIndex(l => l.Info.Id == chosen.Livery.Info.Id));

        var consist = new Consist(_strip.Train.Select(c => c.Coupled).ToArray());
        _facts.Text = consist.Vehicles.Count == 0 ? "" : $"{consist.Vehicles.Count} {(consist.Vehicles.Count == 1 ? "vehicle" : "vehicles")}, {consist.Length:0} m, {consist.Mass / 1000:0} t, "
            + $"{consist.Power / 1e6:0.0} MW{(consist.MaxSpeed is { } speed ? $", up to {SpeedConversion.ToKilometresPerHour(speed):0} km/h" : "")}";
        _problem.Text = consist.Problem switch
        {
            ConsistProblem.Empty => "The track is empty.",
            ConsistProblem.TooManyVehicles => $"A train can have at most {Consist.MostVehicles} vehicles.",
            ConsistProblem.NoDrive => "The train needs a locomotive.",
            ConsistProblem.NoCabInFront => "The first vehicle has no driver's cab in front. Turn it around, or put a locomotive or driving trailer there.",
            _ when _catenary == false && consist.NeedsCatenary => "This line has no overhead line all the way. An electric train will be stranded; take a diesel.",
            _ => "",
        };
        if (_lost > 0) _problem.Text = $"{_lost} of the vehicles from last time are not on this computer any more. {_problem.Text}";
        _drive.Disabled = consist.Problem is not null;
    }
}

/// <summary>A vehicle in the catalogue. A click puts it at the end of the train, or it is dragged to its place.</summary>
public partial class VehicleCard(SidePictures pictures, Carriage carriage, float scale, Action<Carriage> add) : PanelContainer
{
    private readonly StyleBoxFlat _style = new() { BgColor = Usual, ContentMarginLeft = 8, ContentMarginRight = 8, ContentMarginTop = 6, ContentMarginBottom = 6 };
    private static readonly Color Usual = new(0.18f, 0.19f, 0.22f), Under = new(0.26f, 0.28f, 0.32f);
    private bool _pressed;

    /// <summary>For <see cref="TouchTest"/>: whether it is more than a box.</summary>
    internal bool HasModel => carriage.Vehicle.Model is not null;

    public override void _Ready()
    {
        AddThemeStyleboxOverride("panel", _style);
        _style.SetCornerRadiusAll(4);
        var column = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        AddChild(column);
        column.AddChild(new VehiclePicture(pictures.Of(carriage), scale));
        column.AddChild(new Label { Text = carriage.Vehicle.Info.Name, MouseFilter = MouseFilterEnum.Ignore });
        var livery = new Label { Text = carriage.Livery.Info.Name + (carriage.Vehicle.Own ? " (yours)" : ""), MouseFilter = MouseFilterEnum.Ignore, Modulate = new Color(1, 1, 1, 0.65f) };
        livery.AddThemeFontSizeOverride("font_size", 13);
        column.AddChild(livery);
        TooltipText = carriage.Vehicle.Info.Description;
        MouseEntered += () => _style.BgColor = Under;
        MouseExited += () => _style.BgColor = Usual;
    }

    /// <summary>A finger that scrolls the catalogue does not add what it began on.</summary>
    public override void _Notification(int what)
    {
        if (what == NotificationScrollBegin) _pressed = false;
    }

    public override Variant _GetDragData(Vector2 at)
    {
        // Fingers scroll. The buttons below the catalogue change the order.
        if (TouchMode.IsOn) return default;
        _pressed = false;
        return TrainStrip.Take(this, pictures, carriage);
    }

    public override void _GuiInput(InputEvent input)
    {
        if (input is not InputEventMouseButton { ButtonIndex: MouseButton.Left } click) return;
        // On release, because pressing may begin a drag.
        if (!click.Pressed && _pressed) add(carriage);
        _pressed = click.Pressed;
    }
}
