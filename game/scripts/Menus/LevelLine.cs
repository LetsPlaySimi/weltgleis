using System;
using System.Collections.Generic;
using Godot;
using Weltgleis.Game.Style;

namespace Weltgleis.Game;

/// <summary>Levels as stations on a line, of which the train stands at one. A click on a name goes there.</summary>
public partial class LevelLine : Control
{
    private const float Thick = 10, Middle = 24, Names = 56;
    private readonly List<Button> _names = [];
    private int _level = -1;

    public event Action<int>? Chosen;

    public LevelLine(IReadOnlyList<string> names)
    {
        CustomMinimumSize = new Vector2(100, Names + 48);
        for (var i = 0; i < names.Count; i++)
        {
            var at = i;
            var button = new Button { Text = names[i], ThemeTypeVariation = DesignTheme.Quiet, FocusMode = FocusModeEnum.None };
            button.Pressed += () => Chosen?.Invoke(at);
            _names.Add(button);
            AddChild(button);
        }
    }

    /// <summary>Or -1 for none of them.</summary>
    public int Level
    {
        set
        {
            _level = value;
            QueueRedraw();
        }
    }

    private float Width => Size.X / _names.Count;

    public override void _Notification(int what)
    {
        if (what != NotificationResized) return;
        for (var i = 0; i < _names.Count; i++)
        {
            _names[i].Position = new Vector2(i * Width + 4, Names - 4);
            _names[i].Size = new Vector2(Width - 8, 52);
        }
    }

    public override void _Draw()
    {
        float At(int i) => (i + 0.5f) * Width;
        var (ink, accent) = (Design.Colour.Ink, Design.Colour.Accent);
        // The last level is Ultra and more: beyond the line that is usually run.
        DrawRect(new Rect2(At(0), Middle - Thick / 2, At(_names.Count - 2) - At(0), Thick), ink);
        for (var x = At(_names.Count - 2); x < At(_names.Count - 1); x += 30)
            DrawRect(new Rect2(x, Middle - Thick / 2, Math.Min(18, At(_names.Count - 1) - x), Thick), ink);
        if (_level > 0) DrawRect(new Rect2(At(0), Middle - Thick / 2, At(_level) - At(0), Thick), accent);
        for (var i = 0; i < _names.Count; i++)
            DrawRect(new Rect2(At(i) - 6, Middle - 20, 12, 40), i <= _level ? accent : ink);
        if (_level < 0) return;
        DrawRect(new Rect2(At(_level) - 22, Middle - 22, 44, 44), ink);
        DrawRect(new Rect2(At(_level) - 18, Middle - 18, 36, 36), accent);
    }
}
