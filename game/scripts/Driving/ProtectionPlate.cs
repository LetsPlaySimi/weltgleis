using System.Collections.Generic;
using System.Linq;
using Godot;
using Weltgleis.Core.Protection;
using Weltgleis.Core.Units;
using Weltgleis.Core.Variables;
using Weltgleis.Game.Style;
using Weltgleis.Game.Touch;

namespace Weltgleis.Game.Driving;

/// <summary>The lamps of the train protection, the speed it allows, and in words what it wants.</summary>
internal partial class ProtectionPlate : PanelContainer
{
    private const float Side = 64, Gap = 5, NoticeWidth = 560;

    private readonly ITrainProtection _protection;
    private readonly VariableRegistry _registry;
    private readonly List<(Lamp Lamp, Variable Variable)> _lamps = [];
    private readonly LimitSign _limit = new(Side);
    private readonly PanelContainer _box = new();
    private readonly StyleBoxFlat _style = new() { ContentMarginLeft = 12, ContentMarginRight = 12, ContentMarginTop = 5, ContentMarginBottom = 6 };
    private readonly Label _notice = new() { AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(NoticeWidth, 0) };

    public ProtectionPlate(ITrainProtection protection, VariableRegistry registry)
    {
        (_protection, _registry) = (protection, registry);
        ThemeTypeVariation = DesignTheme.Hud;
        Visible = protection.Lamps.Count > 0;
    }

    public override void _Ready()
    {
        var column = new VBoxContainer();
        AddChild(column);
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", (int)Gap);
        column.AddChild(row);
        foreach (var lamp in _protection.Lamps)
        {
            var shown = new Lamp(lamp);
            row.AddChild(shown);
            _lamps.Add((shown, _registry[lamp.Variable]));
        }
        row.AddChild(new Control { CustomMinimumSize = new Vector2(8, 0) });
        row.AddChild(_limit);

        _box.AddThemeStyleboxOverride("panel", _style);
        _box.AddChild(_notice);
        _notice.AddThemeColorOverride("font_color", Colors.White);
        _notice.AddThemeFontOverride("font", Design.SemiBold);
        _notice.AddThemeFontSizeOverride("font_size", 20);
        column.AddChild(_box);
    }

    public void Update()
    {
        if (!Visible) return;
        foreach (var (lamp, variable) in _lamps) lamp.IsLit = variable.Value != 0;
        _limit.Visible = _protection.SupervisedSpeed is not null;
        _limit.Value = $"{SpeedConversion.ToKilometresPerHour(_protection.SupervisedSpeed ?? 0):0}";
        var notice = _protection.Notice;
        _box.Visible = notice is not null;
        if (notice is null) return;
        _style.BgColor = notice.Urgent ? Design.Red : Colors.Transparent;
        var control = notice.Action is { } action ? _protection.Controls.First(c => c.Action == action) : null;
        var verb = notice.Advice is "" || notice.Advice.EndsWith('.') ? "Press" : "press";
        var press = control is null ? "" : $"{verb} {control.Name}{(TouchMode.IsOn ? "" : $" ({ProtectionKeys.NameOf(control.Action)})")}.";
        _notice.Text = string.Join(" ", new[] { notice.Text, notice.Advice, press }.Where(t => t.Length > 0));
    }

    /// <summary>A lamp as it sits in a cab: a square with words, dark until it is lit.</summary>
    private sealed partial class Lamp(ProtectionLamp lamp) : Control
    {
        private static readonly Color Dark = new("23272e"), Faint = new("7b838c");
        private bool _isLit;

        public bool IsLit
        {
            set
            {
                if (value == _isLit) return;
                _isLit = value;
                QueueRedraw();
            }
        }

        public override Vector2 _GetMinimumSize() => new(Side, Side);

        public override void _Draw()
        {
            var (back, ink) = lamp.Colour switch
            {
                LampColour.Blue => (new Color("2a62ff"), Colors.White),
                LampColour.Yellow => (new Color("ffd21f"), Colors.Black),
                LampColour.Red => (new Color("e0281c"), Colors.White),
                _ => (Colors.White, Colors.Black),
            };
            DrawRect(new Rect2(Vector2.Zero, Size), _isLit ? back : Dark);
            var words = lamp.Label.Split(' ');
            var (font, size) = (Design.CondensedBold, words.Length > 1 ? 21 : 28);
            var line = size * 1.02f;
            var middle = Size.Y / 2 - line * (words.Length - 1) / 2;
            foreach (var word in words)
            {
                DrawString(font, new Vector2(0, middle + (font.GetAscent(size) - font.GetDescent(size)) / 2), word, HorizontalAlignment.Center, Size.X, size, _isLit ? ink : Faint);
                middle += line;
            }
        }
    }
}
