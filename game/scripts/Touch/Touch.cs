using System;
using System.Globalization;
using System.Linq;
using Godot;

namespace Weltgleis.Game.Touch;

/// <summary>
/// Whether the game is operated with fingers, and what is larger then. It is on tablets, and with "--touch" also on a computer to try
/// it out: the mouse is a finger then. "--touch 2" also draws everything twice as large, as an iPad does.
/// </summary>
public static class TouchMode
{
    private const float SmallestHeight = 720; // of the window in points; the pages need that much
    private const int FontSize = 18;
    private const float ButtonMargin = 10;    // above and below the text, for about the 44 points that Apple recommends

    public static bool IsOn { get; } = IsTablet || OS.GetCmdlineUserArgs().Contains("--touch");

    /// <summary>Whether the system decides when the game ends, and there is no keyboard to rely on.</summary>
    public static bool IsTablet => OS.HasFeature("mobile");

    /// <summary>Pixels per point.</summary>
    private static float Scale => IsTablet ? DisplayServer.ScreenGetScale()
        : float.TryParse(Main.Option("--touch"), CultureInfo.InvariantCulture, out var scale) && scale is >= 0.5f and <= 4 ? scale : 1;

    /// <summary>"Tap" or "Click", at the beginning of a sentence.</summary>
    public static string Click => IsOn ? "Tap" : "Click";

    /// <summary>To be called once, before there is anything to see.</summary>
    public static void SetUp(Window window)
    {
        if (!IsOn) return;
        if (!IsTablet) Input.EmulateTouchFromMouse = true;
        void Resize() => window.ContentScaleFactor = Math.Max(0.5f, Math.Min(Scale, window.Size.Y / SmallestHeight));
        Resize();
        window.SizeChanged += Resize;
        window.GetTree().NodeAdded += LetScroll;

        // The theme that everything has that does not say otherwise.
        var theme = ThemeDB.GetDefaultTheme();
        theme.DefaultFontSize = FontSize;
        foreach (var type in new[] { "Button", "OptionButton", "CheckBox", "CheckButton", "LineEdit" })
        {
            if (theme.HasFontSize("font_size", type)) theme.SetFontSize("font_size", type, FontSize);
            foreach (var name in theme.GetStyleboxList(type))
            {
                if (name == "focus" || theme.GetStylebox(name, type).Duplicate() is not StyleBox style) continue;
                (style.ContentMarginTop, style.ContentMarginBottom) = (ButtonMargin, ButtonMargin);
                (style.ContentMarginLeft, style.ContentMarginRight) = (Math.Max(style.ContentMarginLeft, 12), Math.Max(style.ContentMarginRight, 12));
                theme.SetStylebox(name, type, style);
            }
        }
        theme.SetConstant("v_separation", "PopupMenu", 22);
        theme.SetConstant("separation", "HBoxContainer", 8);
        theme.SetConstant("separation", "VBoxContainer", 8);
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
        var (safe, size, factor) = (DisplayServer.GetDisplaySafeArea(), window.Size, window.ContentScaleFactor);
        return (Math.Max(0, safe.Position.X) / factor, Math.Max(0, safe.Position.Y) / factor,
            Math.Max(0, size.X - safe.End.X) / factor, Math.Max(0, size.Y - safe.End.Y) / factor);
    }
}
