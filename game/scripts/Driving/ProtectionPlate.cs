using System.Collections.Generic;
using System.Linq;
using Godot;
using Weltgleis.Core.Protection;
using Weltgleis.Core.Units;
using Weltgleis.Core.Variables;
using Weltgleis.Game.Style;

namespace Weltgleis.Game.Driving;

/// <summary>
/// The lamps of the train protection and the speed it allows. A red frame marks what matters now; nothing else appears, so the plate never
/// changes its size.
/// </summary>
internal partial class ProtectionPlate : PanelContainer
{
    private const float Side = 64, Gap = 9;
    private static readonly Color Dark = new("23272e");

    private readonly ITrainProtection _protection;
    private readonly VariableRegistry _registry;
    private readonly List<(Lamp Lamp, Variable Variable)> _lamps = [];
    private readonly LimitSign _limit = new(Side);
    private readonly Field _limitField = new();
    private readonly bool _hasLimits;

    public ProtectionPlate(ITrainProtection protection, VariableRegistry registry)
    {
        (_protection, _registry) = (protection, registry);
        ThemeTypeVariation = DesignTheme.Hud;
        _hasLimits = protection.Controls.Any(c => c.Action == ProtectionAction.Release);
    }

    public override void _Ready()
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", (int)Gap);
        AddChild(row);
        foreach (var lamp in _protection.Lamps)
        {
            var shown = new Lamp(lamp);
            row.AddChild(shown);
            _lamps.Add((shown, _registry[lamp.Variable]));
        }
        if (!_hasLimits) return;
        _limitField.AddChild(_limit);
        row.AddChild(_limitField);
    }

    public void Update()
    {
        var notice = _protection.Notice;
        var isAnswered = false;
        foreach (var (lamp, variable) in _lamps)
        {
            lamp.IsLit = variable.Value != 0;
            lamp.IsMarked = notice is { Urgent: true, Action: { } action } && action == lamp.Answer;
            isAnswered |= lamp.IsMarked;
        }
        _limitField.IsMarked = notice is { Urgent: true } && !isAnswered;
        _limit.Visible = _protection.SupervisedSpeed is not null;
        _limit.Value = $"{SpeedConversion.ToKilometresPerHour(_protection.SupervisedSpeed ?? 0):0}";
    }

    /// <summary>A dark square that can get a red frame, which is drawn into the gap around it.</summary>
    private partial class Field : Control
    {
        private bool _isMarked;

        public bool IsMarked
        {
            get => _isMarked;
            set => Set(ref _isMarked, value);
        }

        protected virtual Color Back => Dark;

        protected void Set(ref bool field, bool value)
        {
            if (value == field) return;
            field = value;
            QueueRedraw();
        }

        public override Vector2 _GetMinimumSize() => new(Side, Side);

        public override void _Draw()
        {
            if (_isMarked) DrawRect(new Rect2(Vector2.Zero, Size).Grow(Gap / 2), Design.Red);
            DrawRect(new Rect2(Vector2.Zero, Size), Back);
        }
    }

    /// <summary>A lamp as it sits in a cab: a square with words, dark until it is lit.</summary>
    private sealed partial class Lamp(ProtectionLamp lamp) : Field
    {
        private static readonly Color Faint = new("7b838c");
        private bool _isLit;

        public ProtectionAction? Answer => lamp.Answer;
        public bool IsLit { set => Set(ref _isLit, value); }

        protected override Color Back => !_isLit ? Dark : lamp.Colour switch
        {
            LampColour.Blue => new Color("2a62ff"),
            LampColour.Yellow => new Color("ffd21f"),
            LampColour.Red => new Color("e0281c"),
            _ => Colors.White,
        };

        public override void _Draw()
        {
            base._Draw();
            var ink = !_isLit ? Faint : lamp.Colour is LampColour.Blue or LampColour.Red ? Colors.White : Colors.Black;
            var words = lamp.Label.Split(' ');
            var (font, size) = (Design.CondensedBold, words.Length > 1 ? 21 : 28);
            var line = size * 1.02f;
            var middle = Size.Y / 2 - line * (words.Length - 1) / 2;
            foreach (var word in words)
            {
                DrawString(font, new Vector2(0, middle + (font.GetAscent(size) - font.GetDescent(size)) / 2), word, HorizontalAlignment.Center, Size.X, size, ink);
                middle += line;
            }
        }
    }
}
