using Weltgleis.Core.Braking;
using Weltgleis.Core.Protection;
using Weltgleis.Core.Signalling;
using Weltgleis.Core.Simulation;
using Weltgleis.Core.Units;
using Weltgleis.Core.Variables;
using Weltgleis.Core.Vehicles;

namespace Weltgleis.Protection.Germany;

/// <summary>Sifa and PZB 90 in one train.</summary>
public sealed class GermanProtection : ITrainProtection
{
    private static readonly ProtectionLamp SifaLamp = new("cab.sifa.lamp", "Sifa", LampColour.White, ProtectionAction.Alive);
    private static readonly ProtectionLamp[] PzbLamps =
    [
        new("cab.pzb.lamp_55", "55", LampColour.Blue), new("cab.pzb.lamp_70", "70", LampColour.Blue), new("cab.pzb.lamp_85", "85", LampColour.Blue),
        new("cab.pzb.lamp_40", "Befehl 40", LampColour.White), new("cab.pzb.lamp_500", "500 Hz", LampColour.Red), new("cab.pzb.lamp_1000", "1000 Hz", LampColour.Yellow, ProtectionAction.Acknowledge),
    ];
    private static readonly ProtectionControl Pedal = new(ProtectionAction.Alive, "cab.sifa.pedal", "Sifa");
    private static readonly ProtectionControl[] PzbButtons =
    [
        new(ProtectionAction.Acknowledge, "cab.pzb.acknowledge", "Wachsam"), new(ProtectionAction.Release, "cab.pzb.release", "Frei"),
        new(ProtectionAction.Override, "cab.pzb.override", "Befehl"),
    ];

    private readonly TrainSimulation _train;
    private readonly ProtectionLevel _level;
    private readonly Magnets _magnets;
    private readonly Sifa _sifa = new();
    private readonly Pzb _pzb;

    /// <param name="signals">All signals of the line.</param>
    public GermanProtection(TrainSimulation train, IReadOnlyList<Signal> signals, ProtectionLevel level)
    {
        // Without a cab in front nobody is there to answer.
        _level = new CoupledVehicle(train.Leader.Definition, train.Leader.Turned).HasLeadingCab ? level : ProtectionLevel.Off;
        (_train, _magnets) = (train, new(signals));
        _pzb = new(Pzb.TypeOf(train.BrakedWeightPercentage, train.Leader.Mode == BrakeMode.G), train.MaxSpeed);
        Lamps = _level switch { ProtectionLevel.Off => [], ProtectionLevel.Vigilance => [SifaLamp], _ => [SifaLamp, .. PzbLamps] };
        Controls = _level switch { ProtectionLevel.Off => [], ProtectionLevel.Vigilance => [Pedal], _ => [Pedal, .. PzbButtons] };
    }

    /// <summary>All variables of the game on a German line. For checking descriptions of cabs.</summary>
    public static VariableRegistry Example() => WorldVariables.Example(train => new GermanProtection(train, [], ProtectionLevel.Off));

    public IReadOnlyList<ProtectionLamp> Lamps { get; }
    public IReadOnlyList<ProtectionControl> Controls { get; }
    public bool Brakes => _sifa.Brakes || _pzb.Braking != PzbBraking.None;
    public double? SupervisedSpeed => _pzb.SupervisedSpeed;
    public bool VigilanceTone => _sifa.Tone;
    public bool Horn => _level == ProtectionLevel.Full && _pzb.Horn;
    /// <summary>What matters most comes first.</summary>
    public ProtectionNotice? Notice => _sifa.Brakes ? _sifa.Notice : _pzb.Braking != PzbBraking.None ? _pzb.Notice : _sifa.Notice ?? _pzb.Notice;

    public void Step(double seconds, double from)
    {
        if (_level == ProtectionLevel.Off) return;
        var isOn = _train.Controls.Key == DriverKey.On;
        _sifa.Step(seconds, isOn ? _train.Speed : 0, _train.Controls.CombinedLever == 0);
        if (_level != ProtectionLevel.Full) return;
        _pzb.Step(seconds, Math.Max(_train.Position - from, 0), _train.Speed, isOn && _train.Controls.Reverser > 0);
        foreach (var magnet in _magnets.Between(from, _train.Position)) _pzb.Pass(magnet);
    }

    public void Register(VariableRegistry registry)
    {
        void Flag(string name, Func<bool> read, Action<bool>? write = null) =>
            registry.Add(new Variable(name, VariableKind.Switch, "", () => read() ? 1 : 0, write is null ? null : v => write(v != 0), 0, 1));

        Flag("cab.sifa.pedal", () => _sifa.Pedal, v => _sifa.Pedal = v);
        Flag("cab.sifa.lamp", () => _sifa.Lamp);
        Flag("cab.sifa.tone", () => _sifa.Tone);
        Flag("cab.pzb.acknowledge", () => _pzb.Acknowledge, v => _pzb.Acknowledge = v);
        Flag("cab.pzb.release", () => _pzb.Release, v => _pzb.Release = v);
        Flag("cab.pzb.override", () => _pzb.Override, v => _pzb.Override = v);
        Flag("cab.pzb.lamp_55", () => _pzb.LampOf(PzbType.U));
        Flag("cab.pzb.lamp_70", () => _pzb.LampOf(PzbType.M));
        Flag("cab.pzb.lamp_85", () => _pzb.LampOf(PzbType.O));
        Flag("cab.pzb.lamp_40", () => _pzb.LampOverride);
        Flag("cab.pzb.lamp_500", () => _pzb.Lamp500);
        Flag("cab.pzb.lamp_1000", () => _pzb.Lamp1000);
        Flag("cab.pzb.too_fast", () => _pzb.TooFastWarning);
        Flag("cab.pzb.brakes", () => _pzb.Braking != PzbBraking.None);
        Flag("cab.pzb.horn", () => Horn);
        registry.Add(new Variable("cab.pzb.limit_kmh", VariableKind.Number, "km/h", () => SpeedConversion.ToKilometresPerHour(SupervisedSpeed ?? 0)));
    }
}
