using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using Weltgleis.Game.Style;
using Weltgleis.Game.Touch;
using Weltgleis.Game.Trains;
using Weltgleis.Geo;

namespace Weltgleis.Game;

/// <summary>What a page is made of below its head.</summary>
public enum PageLayout
{
    /// <summary>A column, and the map beside it.</summary>
    Map,
    /// <summary>One box that fills the window.</summary>
    Wide,
    /// <summary>The page puts its own boxes there.</summary>
    Free,
}

/// <summary>
/// A page behind the main menu. It lies on the picture of the menu with air around it: the way back and the title on
/// top, boxes below.
/// </summary>
public abstract partial class Page : Control
{
    protected const float Gap = 24;
    private const string Sure = "Sure?";

    private readonly string _title;
    private readonly PageLayout _layout;
    private readonly Action _back;
    private readonly IconButton _backButton = new(Glyph.Back, "Menu") { CustomMinimumSize = new Vector2(150, 78) };

    protected Page(Library library, string title, Action back, PageLayout layout = PageLayout.Map)
    {
        (Library, _title, _back, _layout) = (library, title, back, layout);
        Map = layout == PageLayout.Map ? CreateMap() : null!;
    }

    protected Library Library { get; }
    protected RailMap Map { get; }
    /// <summary>How wide the column beside the map is, and what is left around its content.</summary>
    protected virtual float ColumnWidth => 640;
    protected virtual int ColumnPadding => 24;
    /// <summary>The column of the first box, on pages that are not <see cref="PageLayout.Free"/>.</summary>
    protected VBoxContainer Column { get; private set; } = null!;
    /// <summary>The boxes of the page, side by side.</summary>
    protected HBoxContainer Body { get; } = new();
    /// <summary>The place at the top right.</summary>
    protected HBoxContainer Corner { get; } = new();

    /// <summary>What the button back says: where it leads.</summary>
    public string BackText
    {
        set => _backButton.Text = value;
    }

    protected virtual RailMap CreateMap() => new(Library.Tiles);

    /// <summary>Called whenever the page appears.</summary>
    public abstract void Open();

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        var margin = new MarginContainer { MouseFilter = MouseFilterEnum.Ignore };
        var safe = TouchMode.Margins(GetWindow());
        foreach (var (side, room) in new[] { ("left", 80 + safe.Left), ("right", 80 + safe.Right), ("top", 48 + safe.Top), ("bottom", 64 + safe.Bottom) })
            margin.AddThemeConstantOverride($"margin_{side}", (int)room);
        AddChild(margin);
        margin.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var all = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        all.AddThemeConstantOverride("separation", 34);
        margin.AddChild(all);

        var head = new HBoxContainer { CustomMinimumSize = new Vector2(0, 78), MouseFilter = MouseFilterEnum.Ignore };
        head.AddThemeConstantOverride("separation", 20);
        all.AddChild(head);
        _backButton.Pressed += _back;
        head.AddChild(_backButton);
        var plate = new PanelContainer { ThemeTypeVariation = DesignTheme.Framed };
        var room34 = new MarginContainer();
        foreach (var side in new[] { "left", "right" }) room34.AddThemeConstantOverride($"margin_{side}", 34);
        room34.AddChild(new Label { Text = _title, ThemeTypeVariation = DesignTheme.PageTitle, VerticalAlignment = VerticalAlignment.Center });
        plate.AddChild(room34);
        head.AddChild(plate);
        head.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore });
        head.AddChild(Corner);

        Body.SizeFlagsVertical = SizeFlags.ExpandFill;
        Body.MouseFilter = MouseFilterEnum.Ignore;
        Body.AddThemeConstantOverride("separation", (int)Gap);
        all.AddChild(Body);
        if (_layout == PageLayout.Wide) Column = AddBox();
        else if (_layout == PageLayout.Map)
        {
            Column = AddBox(ColumnWidth, ColumnPadding);
            var frame = new PanelContainer { ThemeTypeVariation = DesignTheme.Framed, SizeFlagsHorizontal = SizeFlags.ExpandFill };
            frame.AddChild(Map);
            Body.AddChild(frame);
        }
        Fill();
    }

    /// <summary>Adds a box to the page and returns the column in it.</summary>
    /// <param name="width">Or 0 for one that takes the room that is left.</param>
    /// <param name="padding">Around the column.</param>
    protected VBoxContainer AddBox(float width = 0, int padding = 24, Container? into = null)
    {
        var box = new PanelContainer { ThemeTypeVariation = DesignTheme.Framed, CustomMinimumSize = new Vector2(width, 0), SizeFlagsVertical = SizeFlags.ExpandFill };
        if (width == 0) box.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var margin = new MarginContainer();
        foreach (var side in new[] { "left", "right", "top", "bottom" }) margin.AddThemeConstantOverride($"margin_{side}", padding);
        box.AddChild(margin);
        var column = new VBoxContainer();
        margin.AddChild(column);
        (into ?? Body).AddChild(box);
        return column;
    }

    /// <summary>Puts the content into the page.</summary>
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

    protected static IconButton Button(string glyph, string text, Action pressed, string look = "")
    {
        var button = new IconButton(glyph, text) { ThemeTypeVariation = look };
        button.Pressed += pressed;
        return button;
    }

    /// <summary>A button that asks once more before it deletes something.</summary>
    protected static Button DeleteButton(string text, Action delete, string look = "")
    {
        var button = new IconButton(Glyph.Trash, text) { ThemeTypeVariation = look };
        void Calm() => (button.Text, button.ThemeTypeVariation) = (text, look);
        button.Pressed += () =>
        {
            if (button.Text == Sure)
            {
                Calm();
                delete();
            }
            else (button.Text, button.ThemeTypeVariation) = (Sure, DesignTheme.Danger);
        };
        button.MouseExited += Calm;
        return button;
    }

    /// <summary>Blocks side by side of which one is chosen.</summary>
    protected static HBoxContainer Segments(IReadOnlyList<string> names, int chosen, Action<int> choose)
    {
        var row = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ShrinkBegin, SizeFlagsVertical = SizeFlags.ShrinkCenter };
        row.AddThemeConstantOverride("separation", -Design.Colour.Border);
        var group = new ButtonGroup();
        for (var i = 0; i < names.Count; i++)
        {
            var at = i;
            var button = new Button { Text = names[i], ToggleMode = true, ButtonGroup = group, FocusMode = FocusModeEnum.None, ThemeTypeVariation = DesignTheme.Small };
            button.SetPressedNoSignal(i == chosen);
            button.Pressed += () => choose(at);
            row.AddChild(button);
        }
        return row;
    }

    /// <summary>A list that scrolls and takes the space that is left.</summary>
    protected VBoxContainer AddList(Container? into = null)
    {
        var scroll = new ScrollContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            // A finger that trembles does not scroll, but presses the button under it.
            ScrollDeadzone = TouchMode.IsOn ? 12 : 0,
        };
        var list = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        list.AddThemeConstantOverride("separation", 0);
        scroll.AddChild(list);
        (into ?? Column).AddChild(scroll);
        return list;
    }

    /// <summary>A row of a list with a wide button and smaller ones beside it.</summary>
    protected static HBoxContainer Row(Button main, params Button[] others)
    {
        var row = new HBoxContainer();
        main.ThemeTypeVariation = DesignTheme.Line;
        main.Alignment = HorizontalAlignment.Left;
        main.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        main.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        row.AddChild(main);
        foreach (var other in others)
        {
            if (other.ThemeTypeVariation == "") other.ThemeTypeVariation = DesignTheme.Small;
            other.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            row.AddChild(other);
        }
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

    private bool _taking;

    /// <summary>Own vehicles have no pictures until somebody takes them.</summary>
    /// <param name="taken">Called after each one.</param>
    protected async void TakePictures(Action taken)
    {
        if (_taking) return;
        _taking = true;
        try
        {
            foreach (var carriage in SidePictures.Missing(Library.Stock()))
            {
                await SidePictures.Take(this, carriage);
                if (!IsInstanceValid(this)) return;
                taken();
            }
        }
        catch (Exception e)
        {
            GD.PushWarning($"Pictures of vehicles: {e.Message}");
        }
        _taking = false;
    }

    protected static Color Downloaded => Design.Green;
    protected static Color Chosen => Design.Colour.Accent;

    protected static Color ColourOf(NetworkSection section) => section.Electrified ? Design.Colour.Ink : Design.Diesel;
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
