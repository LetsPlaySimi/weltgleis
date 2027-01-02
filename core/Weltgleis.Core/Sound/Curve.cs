namespace Weltgleis.Core.Sound;

/// <summary>Straight lines between points. Before the first and after the last it stays level.</summary>
internal sealed class Curve
{
    private readonly double[] _x, _y;

    public Curve(SoundCurve curve)
    {
        Input = curve.Input;
        _x = [.. curve.Points.Select(p => p[0])];
        _y = [.. curve.Points.Select(p => p[1])];
    }

    public SoundInput Input { get; }

    public static bool IsPossible(double[][]? points)
    {
        if (points is not { Length: > 0 }) return false;
        for (var i = 0; i < points.Length; i++)
            if (points[i] is not { Length: 2 } p || !double.IsFinite(p[0]) || !double.IsFinite(p[1]) || i > 0 && p[0] <= points[i - 1][0]) return false;
        return true;
    }

    public double At(double x)
    {
        if (!(x > _x[0])) return _y[0];
        for (var i = 1; i < _x.Length; i++)
            if (x < _x[i]) return _y[i - 1] + (_y[i] - _y[i - 1]) * (x - _x[i - 1]) / (_x[i] - _x[i - 1]);
        return _y[^1];
    }
}
