using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Weltgleis.Core.Simulation;
using Weltgleis.Core.Timetables;
using Weltgleis.Core.Units;
using Weltgleis.Core.Vehicles;
using Weltgleis.Game.Style;
using Weltgleis.Game.Touch;
using Weltgleis.Geo.Trains;

namespace Weltgleis.Game.Trains;

/// <summary>Puts a train together before a drive: the vehicles on this computer above, the train on its track below.</summary>
/// <param name="drive">Called with the finished train.</param>
/// <param name="more">Leads to the downloads, or null where that is not possible.</param>
public partial class TrainPage(Library library, Action back, Action<IReadOnlyList<Carriage>> drive, Action? more) : Page(library, "Your train", back, PageLayout.Wide)
{
    private const float CardScale = 8; // pixels per metre

    private static readonly (string Name, VehicleKind? Kind)[] Kinds =
        [("All", null), ("Locomotives", VehicleKind.Locomotive), ("Coaches", VehicleKind.Coach), ("Wagons", VehicleKind.Wagon)];

    private static readonly (string Name, StopPattern Pattern)[] Timetables =
        [("Chosen stations", StopPattern.Chosen), ("Every station", StopPattern.Every), ("None", StopPattern.Free)];

    private readonly TrainStrip _strip = new(library.Pictures);
    private readonly Label _route = Text(), _problem = new();
    private readonly Label _name = new() { ThemeTypeVariation = DesignTheme.Strong, CustomMinimumSize = new Vector2(300, 0), ClipText = true };
    private readonly HFlowContainer _stock = VehicleCard.Grid();
    private readonly OptionButton _livery = new() { FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(230, 0) };
    private readonly LineEdit _line = new() { PlaceholderText = "for example RE6", MaxLength = TrainService.LongestLine, CustomMinimumSize = new Vector2(230, 0) };
    private readonly LineEdit _destination = new() { PlaceholderText = "the last station", MaxLength = TrainService.LongestDestination, CustomMinimumSize = new Vector2(330, 0) };
    private readonly Fact _count = new("Vehicles"), _length = new("Length"), _weight = new("Weight"), _power = new("Power"), _speed = new("Top speed");
    private readonly PanelContainer _warning = new() { ThemeTypeVariation = DesignTheme.Warning, SizeFlagsVertical = SizeFlags.ShrinkCenter };
    private readonly List<Button> _edits = [];
    private Button _drive = null!;
    private VehicleKind? _kind;
    private bool? _catenary;
    private int _visit, _lost;
    private Carriage? _put;

    protected override void Fill()
    {
        var above = new HBoxContainer();
        above.AddThemeConstantOverride("separation", 28);
        above.AddChild(Segments(Kinds.Select(k => k.Name).ToArray(), 0, i =>
        {
            _kind = Kinds[i].Kind;
            ShowStock();
        }));
        (_route.SizeFlagsHorizontal, _route.HorizontalAlignment) = (SizeFlags.ExpandFill, HorizontalAlignment.Right);
        above.AddChild(_route);
        Column.AddChild(above);
        if (more is not null) Corner.AddChild(Button(Glyph.Plus, "Get more vehicles", more));
        BackText = "Back";
        AddList().AddChild(_stock);

        var choice = new HBoxContainer();
        choice.AddThemeConstantOverride("separation", 16);
        choice.AddChild(new DirectionArrow());
        choice.AddChild(_name);
        _livery.ItemSelected += i => _strip.Replace(_strip.ChosenCarriage! with { Livery = _strip.ChosenCarriage.Vehicle.Liveries[(int)i] });
        choice.AddChild(_livery);
        foreach (var (glyph, text, action) in new (string, string, Action)[]
                 {
                     (Glyph.Back, "Move forward", () => _strip.Move(-1)),
                     (Glyph.Forward, "Move back", () => _strip.Move(1)),
                     (Glyph.Turn, "Turn around", () => _strip.Replace(_strip.ChosenCarriage! with { Turned = !_strip.ChosenCarriage.Turned })),
                     (Glyph.Trash, "Remove", _strip.Remove),
                 })
        {
            var button = Button(glyph, text, action, DesignTheme.Small);
            button.CustomMinimumSize = new Vector2(0, 62);
            _edits.Add(button);
            choice.AddChild(button);
        }
        Column.AddChild(choice);

        var scroll = new ScrollContainer { CustomMinimumSize = new Vector2(0, 150), VerticalScrollMode = ScrollContainer.ScrollMode.Disabled, ScrollDeadzone = TouchMode.IsOn ? 12 : 0 };
        scroll.AddChild(_strip);
        Column.AddChild(scroll);
        _strip.Changed += Refresh;

        var facts = new HBoxContainer();
        facts.AddThemeConstantOverride("separation", 28);
        foreach (var fact in new[] { _count, _length, _weight, _power, _speed })
        {
            if (fact != _count) facts.AddChild(new VSeparator());
            facts.AddChild(fact);
        }
        facts.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        var signs = new GridContainer { Columns = 2, TooltipText = "Only some vehicles have signs that can show it." };
        signs.AddThemeConstantOverride("h_separation", 12);
        signs.AddChild(new Label { Text = "Line on the signs", ThemeTypeVariation = DesignTheme.Note });
        signs.AddChild(new Label { Text = "Destination", ThemeTypeVariation = DesignTheme.Note });
        signs.AddChild(_line);
        signs.AddChild(_destination);
        facts.AddChild(signs);
        Column.AddChild(facts);

        var end = new HBoxContainer();
        end.AddThemeConstantOverride("separation", 20);
        var empty = Button("Empty the track", () => _strip.Show([]));
        empty.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        end.AddChild(empty);
        end.AddChild(new Label { Text = "Timetable", ThemeTypeVariation = DesignTheme.Note, SizeFlagsVertical = SizeFlags.ShrinkCenter });
        var timetable = Segments(Timetables.Select(t => t.Name).ToArray(), Array.FindIndex(Timetables, t => t.Pattern == Design.Settings.Stops),
            i => Design.Change(Design.Settings with { Stops = Timetables[i].Pattern }));
        timetable.TooltipText = "Where the train calls: where the route was made to stop, at every platform, or you drive as you like.";
        end.AddChild(timetable);
        end.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        _problem.AddThemeColorOverride("font_color", Colors.Black);
        _problem.AddThemeFontOverride("font", Design.SemiBold);
        _warning.AddChild(_problem);
        end.AddChild(_warning);
        _drive = Button(Glyph.Play, "Drive", () =>
        {
            Library.Trains.Plan = _strip.Train.Select(c => c.Planned).ToArray();
            Library.Trains.Service = new(_line.Text, _destination.Text);
            drive(_strip.Train.ToArray());
        }, DesignTheme.Primary);
        _drive.CustomMinimumSize = new Vector2(360, 80);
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

    /// <summary>Puts a vehicle on the track the next time the page appears.</summary>
    public void Put(Carriage? carriage) => _put = carriage;

    /// <summary>A locomotive takes the place of the one in front; anything else is coupled at the end.</summary>
    private static IReadOnlyList<Carriage> With(IReadOnlyList<Carriage> train, Carriage carriage)
    {
        if (carriage.Vehicle.Info.Kind != VehicleKind.Locomotive) return [.. train, carriage];
        var rest = train.Count > 0 && train[0].Vehicle.Info.Kind == VehicleKind.Locomotive ? train.Skip(1) : train;
        return [carriage, .. rest];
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
        _name.Text = chosen is null ? $"{TouchMode.Click} a vehicle to change it." : $"{_strip.Chosen + 1}. {chosen.Name}{(chosen.Turned ? " (turned around)" : "")}";
        foreach (var button in _edits) button.Disabled = chosen is null;
        _livery.Visible = chosen is { Vehicle.Liveries.Count: > 1 };
        _livery.Clear();
        foreach (var livery in chosen?.Vehicle.Liveries ?? []) _livery.AddItem(livery.Info.Name);
        if (chosen is not null) _livery.Select(chosen.Vehicle.Liveries.ToList().FindIndex(l => l.Info.Id == chosen.Livery.Info.Id));

        var consist = new Consist(_strip.Train.Select(c => c.Coupled).ToArray());
        var empty = consist.Vehicles.Count == 0;
        _count.Show($"{consist.Vehicles.Count}");
        _length.Show(empty ? "" : $"{consist.Length:0}", "m");
        _weight.Show(empty ? "" : $"{consist.Mass / 1000:0}", "t");
        _power.Show(empty ? "" : $"{consist.Power / 1e6:0.0}", "MW");
        _speed.Show(consist.MaxSpeed is { } speed ? $"{SpeedConversion.ToKilometresPerHour(speed):0}" : "", "km/h");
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
        _warning.Visible = _problem.Text.Length > 0;
        // A long one is broken into lines.
        _problem.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _problem.CustomMinimumSize = new Vector2(Math.Min(760, _problem.Text.Length * 11), 0);
        _drive.Disabled = consist.Problem is not null;
    }
}
