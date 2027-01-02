using System.Collections.Generic;
using Godot;
using Weltgleis.Core.Protection;
using Weltgleis.Core.Variables;

namespace Weltgleis.Game.Driving;

/// <summary>The keys of the train protection. They are held down like the buttons in a cab, so letting go counts as well.</summary>
internal sealed class ProtectionKeys(ITrainProtection protection, VariableRegistry registry)
{
    private readonly Dictionary<ProtectionAction, int> _held = []; // and for how many frames

    private static (Key Key, JoyButton Button) Of(ProtectionAction action) => action switch
    {
        ProtectionAction.Alive => (Key.Key1, JoyButton.LeftStick),
        ProtectionAction.Acknowledge => (Key.Key2, JoyButton.RightStick),
        ProtectionAction.Release => (Key.Key3, JoyButton.Start),
        _ => (Key.Key4, JoyButton.Invalid),
    };

    public static string NameOf(ProtectionAction action) => OS.GetKeycodeString(Of(action).Key);

    // By their place on the keyboard: not every country has the figures without the shift key.
    private static bool IsDown(ProtectionAction action) =>
        Input.IsPhysicalKeyPressed(Of(action).Key) || Of(action).Button is not JoyButton.Invalid and var button && Input.IsJoyButtonPressed(0, button);

    public void Press(InputEvent input)
    {
        foreach (var control in protection.Controls)
        {
            var (key, button) = Of(control.Action);
            if (input is not InputEventKey { Pressed: true, Echo: false } k || k.PhysicalKeycode != key)
                if (input is not InputEventJoypadButton { Pressed: true } b || b.ButtonIndex != button) continue;
            registry[control.Variable].TryWrite(1);
            _held[control.Action] = 0;
        }
    }

    /// <summary>Once in every frame, before the train moves. Even the shortest press lasts for one of them.</summary>
    public void Update()
    {
        foreach (var control in protection.Controls)
        {
            if (!_held.TryGetValue(control.Action, out var frames)) continue;
            _held[control.Action] = frames + 1;
            if (frames == 0 || IsDown(control.Action)) continue;
            registry[control.Variable].TryWrite(0);
            _held.Remove(control.Action);
        }
    }
}
