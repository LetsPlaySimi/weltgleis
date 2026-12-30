using Godot;

namespace Weltgleis.Game;

/// <summary>A bar and a percentage, nothing more.</summary>
public partial class LoadingScreen : CanvasLayer
{
    private readonly ProgressBar _bar = new() { MaxValue = 1, Step = 0.001, ShowPercentage = false, CustomMinimumSize = new Vector2(500, 30) };
    private readonly Label _percent = new() { Text = "0 %", HorizontalAlignment = HorizontalAlignment.Center };
    // Written in the background.
    private double _progress;

    public LoadingScreen(string name)
    {
        Layer = 10;
        var background = new ColorRect { Color = new Color(0.08f, 0.08f, 0.09f) };
        AddChild(background);
        background.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var centre = new CenterContainer();
        background.AddChild(centre);
        centre.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var column = new VBoxContainer();
        centre.AddChild(column);
        column.AddChild(new Label { Text = $"Loading {name}", HorizontalAlignment = HorizontalAlignment.Center });
        column.AddChild(_bar);
        column.AddChild(_percent);
    }

    /// <summary>From 0 to 1. May be called from any thread.</summary>
    public void Report(double progress) => System.Threading.Volatile.Write(ref _progress, progress);

    public override void _Process(double delta)
    {
        var progress = System.Threading.Volatile.Read(ref _progress);
        _bar.Value = progress;
        _percent.Text = $"{progress * 100:0} %";
    }
}
