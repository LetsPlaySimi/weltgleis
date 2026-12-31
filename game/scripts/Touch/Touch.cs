using System;
using System.Linq;
using Godot;

namespace Weltgleis.Game.Touch;

/// <summary>
/// Whether the game is operated with fingers, and what is larger then. It is on tablets, and with "--touch" also on a computer to try
/// it out: the mouse is a finger then.
/// </summary>
public static class TouchMode
{
    public static bool IsOn { get; } = IsTablet || OS.GetCmdlineUserArgs().Contains("--touch");

    /// <summary>Whether the system decides when the game ends, and there is no keyboard to rely on.</summary>
    public static bool IsTablet => OS.HasFeature("mobile");

    /// <summary>"Tap" or "Click", at the beginning of a sentence.</summary>
    public static string Click => IsOn ? "Tap" : "Click";

    /// <summary>To be called once, before there is anything to see.</summary>
    public static void SetUp(Window window)
    {
        if (!IsOn) return;
        if (!IsTablet) Input.EmulateTouchFromMouse = true;
        window.GetTree().NodeAdded += LetScroll;
    }

    /// <summary>A list also scrolls when the finger begins on a button or a card in it. Usually these keep the finger for themselves.</summary>
    private static void LetScroll(Node node)
    {
        if (node is not (BaseButton or PanelContainer) || node is not Control { MouseFilter: Control.MouseFilterEnum.Stop } control) return;
        for (var parent = node.GetParent(); parent is Control; parent = parent.GetParent())
            if (parent is ScrollContainer) { control.MouseFilter = Control.MouseFilterEnum.Pass; return; }
    }

    /// <summary>How far to stay away from the edges, where the corners are round and the system has its own things: left, top, right, bottom in points.</summary>
    public static (float Left, float Top, float Right, float Bottom) Margins(Window window)
    {
        if (!IsTablet) return default;
        var (safe, size, factor) = (DisplayServer.GetDisplaySafeArea(), window.Size, window.GetFinalTransform().Scale.X);
        return (Math.Max(0, safe.Position.X) / factor, Math.Max(0, safe.Position.Y) / factor,
            Math.Max(0, size.X - safe.End.X) / factor, Math.Max(0, size.Y - safe.End.Y) / factor);
    }
}
