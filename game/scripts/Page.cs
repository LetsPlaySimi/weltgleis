using System;
using Godot;
using Weltgleis.Game.Touch;
using Weltgleis.Geo;

namespace Weltgleis.Game;

/// <summary>A page of the main menu: a panel on the left and the map beside it, or a panel that fills the window.</summary>
public abstract partial class Page : Control
{
    protected const float PanelWidth = 440;
    private const string Sure = "Sure?";

    protected static readonly Color Electrified = new(0.2f, 0.27f, 0.55f), Diesel = new(0.55f, 0.35f, 0.15f);
    protected static readonly Color Downloaded = new(0.05f, 0.6f, 0.2f), Chosen = new(0.95f, 0.35f, 0);

    private readonly string _title;
    private readonly bool _wide;

    /// <param name="wide">Fills the window. There is no map then.</param>
    protected Page(Library library, string title, bool wide = false)
    {
        (Library, _title, _wide) = (library, title, wide);
        Map = wide ? null! : CreateMap();
    }

    protected Library Library { get; }
    protected RailMap Map { get; }
    protected VBoxContainer Column { get; } = new();

    protected virtual RailMap CreateMap() => new(Library.Tiles, PanelWidth);

    /// <summary>Called whenever the page appears.</summary>
    public abstract void Open();

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        if (!_wide) AddChild(Map);
        var panel = new PanelContainer { CustomMinimumSize = new Vector2(PanelWidth, 0), MouseFilter = MouseFilterEnum.Stop };
        panel.AddThemeStyleboxOverride("panel", new StyleBoxFlat { BgColor = new Color(0.12f, 0.13f, 0.15f) });
        AddChild(panel);
        panel.SetAnchorsAndOffsetsPreset(_wide ? LayoutPreset.FullRect : LayoutPreset.LeftWide);
        var margin = new MarginContainer();
        var safe = TouchMode.Margins(GetWindow());
        foreach (var (side, more) in new[] { ("left", safe.Left), ("right", _wide ? safe.Right : 0), ("top", safe.Top), ("bottom", safe.Bottom) })
            margin.AddThemeConstantOverride($"margin_{side}", 12 + (int)more);
        panel.AddChild(margin);
        Column.AddThemeConstantOverride("separation", 10);
        margin.AddChild(Column);
        var title = new Label { Text = _title };
        title.AddThemeFontSizeOverride("font_size", 26);
        Column.AddChild(title);
        Fill();
    }

    /// <summary>Puts the content into the column.</summary>
    protected abstract void Fill();

    protected static Label Text(string text = "") => new()
    {
        Text = text,
        AutowrapMode = TextServer.AutowrapMode.WordSmart,
        CustomMinimumSize = new Vector2(100, 0),
    };

    protected static Button Button(string text, Action pressed)
    {
        // Without focus, so that no key presses a button by accident.
        var button = new Button { Text = text, FocusMode = FocusModeEnum.None };
        button.Pressed += pressed;
        return button;
    }

    /// <summary>A button that asks once more before it deletes something.</summary>
    protected static Button DeleteButton(string text, Action delete)
    {
        var button = new Button { Text = text, FocusMode = FocusModeEnum.None };
        button.Pressed += () =>
        {
            if (button.Text == Sure)
            {
                button.Text = text;
                delete();
            }
            else button.Text = Sure;
        };
        button.MouseExited += () => button.Text = text;
        return button;
    }

    /// <summary>A list that scrolls and takes the space that is left.</summary>
    protected VBoxContainer AddList()
    {
        var scroll = new ScrollContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            // A finger that trembles does not scroll, but presses the button under it.
            ScrollDeadzone = TouchMode.IsOn ? 12 : 0,
        };
        var list = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        scroll.AddChild(list);
        Column.AddChild(scroll);
        return list;
    }

    /// <summary>A row with a wide button and smaller ones beside it.</summary>
    protected static HBoxContainer Row(Button main, params Button[] others)
    {
        var row = new HBoxContainer();
        main.Alignment = HorizontalAlignment.Left;
        main.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        main.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        row.AddChild(main);
        foreach (var other in others) row.AddChild(other);
        return row;
    }

    protected static void Clear(Node list)
    {
        foreach (var child in list.GetChildren())
        {
            list.RemoveChild(child);
            child.QueueFree();
        }
    }

    protected static Color ColourOf(NetworkSection section) => section.Electrified ? Electrified : Diesel;
}

/// <summary>Shows how far the job in the background is, and stops it on request.</summary>
public partial class JobBar : VBoxContainer
{
    private readonly Label _status = new() { AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(100, 0) };
    private readonly ProgressBar _bar = new() { MaxValue = 1, Step = 0.001 };
    private readonly Button _stop = new() { Text = "Stop", FocusMode = FocusModeEnum.None };
    private Job? _watched;

    /// <summary>Raised when a job has ended, whether it worked or not.</summary>
    public event Action<Job>? Finished;

    public override void _Ready()
    {
        AddChild(_status);
        AddChild(_bar);
        AddChild(_stop);
        _stop.Pressed += () => _watched?.Cancel();
    }

    /// <summary>Something to say while nothing is running.</summary>
    public string Message { get; set; } = "";

    public override void _Process(double delta)
    {
        if (Job.IsBusy) _watched = Job.Current;
        if (_watched is { IsRunning: false } done)
        {
            _watched = null;
            Message = done.Outcome;
            Finished?.Invoke(done);
        }
        _bar.Visible = _stop.Visible = _watched is not null;
        if (_watched is { } job)
        {
            var progress = job.Progress;
            _bar.Value = progress.Fraction;
            _status.Text = progress.Stage + (progress.Received > 0 ? $", {progress.Received / 1e6:0} MB so far" : "");
        }
        else _status.Text = Message;
        _status.Visible = _status.Text.Length > 0;
    }
}
