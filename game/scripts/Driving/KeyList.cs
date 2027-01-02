using System.Linq;
using Godot;
using Weltgleis.Core.Protection;
using Weltgleis.Game.Style;
using Weltgleis.Game.Touch;

namespace Weltgleis.Game.Driving;

/// <summary>What operates the train: the keys, or on a tablet what the fingers do.</summary>
internal static class KeyList
{
    private static readonly (string[] Keys, string What)[] Keys =
    [
        (["↑", "↓", "X"], "combined lever (traction / electric brake), X = zero"),
        (["D", "A", "S"], "train brake more / less, S (hold) = fill"),
        (["Space"], "emergency brake"),
        (["E", "Q"], "direct brake more / less"),
        (["R", "F"], "AFB target speed +/- 10 km/h (0 = off)"),
        (["K"], "key: insert, turn, take out (only in neutral)"),
        (["PgUp", "PgDn"], "direction (only at standstill)"),
        (["I", "O", "U"], "doors left / right: release, close · U (hold) = open all"),
        (["T", "Shift"], "horn (hold), with Shift the high one"),
        (["W", "B", "J"], "wipers · main switch · compressor"),
        (["P", "G", "L", "N"], "parking brake · sand · rail condition · next signal"),
        (["M", "C", "H"], "map and destination · camera · these keys"),
        (["Tab"], "timetable"),
        (["V", "Backspace", "Esc"], "change the train · start again · pause"),
    ];

    private static readonly (string[] Keys, string What)[] SifaKeys = [(["1"], "Sifa: awake, every 30 seconds · after its braking: lever to zero first")];
    private static readonly (string[] Keys, string What)[] PzbKeys = [(["2", "3", "4"], "PZB: Wachsam = signal seen · Frei = release · Befehl = pass at stop")];

    private const string Camera = "Right mouse button looks around, wheel zooms. In the cab the mouse works the levers.";

    private const string Fingers = """
        One finger looks around, two come closer or go further away.
        Camera changes between outside and the cab.

        In the cab the levers, buttons and screens work with the
        fingers, several at once. The desk with levers for the
        thumbs can be shown there as well.

        To drive off: turn the key on, choose Forward, release the
        parking brake and the train brake, and give some power.
        The doors have to be closed and the main switch on.
        The AFB keeps a speed by itself. Signal clears the next
        signal or puts it back to stop.

        Map shows the line; a tap on a track makes it the destination.
        Menu stops the time. Another train and a new start are there.
        """;

    private const string SifaFingers = "\n\nSifa asks every 30 seconds whether you are awake: tap it.\nAfter a forced braking put the power to zero first.";

    private const string PzbFingers = """


        Wachsam says that you have seen a signal that announces a stop
        or a low speed: within 4 seconds after it. Frei releases you
        from its limit and from a forced braking. Befehl is held to
        pass a signal at stop.
        """;

    /// <param name="protection">Its keys are only in the list if there are any.</param>
    public static VBoxContainer Make(ITrainProtection? protection)
    {
        var list = new VBoxContainer();
        list.AddThemeConstantOverride("separation", 0);
        bool Has(ProtectionAction action) => protection?.Controls.Any(c => c.Action == action) == true;
        var (sifa, pzb) = (Has(ProtectionAction.Alive), Has(ProtectionAction.Acknowledge));
        list.AddChild(new Label { Text = TouchMode.IsOn ? "Fingers" : "Keys", ThemeTypeVariation = DesignTheme.Heading });
        if (TouchMode.IsOn)
        {
            list.AddChild(new Label { Text = Fingers + (sifa ? SifaFingers : "") + (pzb ? PzbFingers : "") });
            return list;
        }
        foreach (var (keys, what) in Keys.Concat(sifa ? SifaKeys : []).Concat(pzb ? PzbKeys : []))
        {
            list.AddChild(Rule());
            var row = new HBoxContainer();
            var caps = new HBoxContainer { CustomMinimumSize = new Vector2(232, 0) };
            caps.AddThemeConstantOverride("separation", 8);
            foreach (var key in keys)
            {
                var cap = new PanelContainer { ThemeTypeVariation = DesignTheme.Cap };
                cap.AddChild(new Label { Text = key, HorizontalAlignment = HorizontalAlignment.Center, CustomMinimumSize = new Vector2(20, 0), ThemeTypeVariation = DesignTheme.Note });
                caps.AddChild(cap);
            }
            row.AddChild(caps);
            row.AddChild(new Label { Text = what, VerticalAlignment = VerticalAlignment.Center, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });
            list.AddChild(row);
        }
        list.AddChild(Rule());
        list.AddChild(new Label { Text = Camera, ThemeTypeVariation = DesignTheme.Note });
        return list;
    }

    private static HSeparator Rule()
    {
        var rule = new HSeparator();
        rule.AddThemeConstantOverride("separation", 14);
        return rule;
    }
}
