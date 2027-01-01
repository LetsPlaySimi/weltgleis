namespace Weltgleis.Core.Looks;

/// <summary>
/// How far the landscape is blurred by the speed of the train, like the picture of a camera on board whose shutter stays open for a moment.
/// Only the speed counts, and neither how many pictures the computer draws nor what the player does to the view. All numbers are chosen
/// by eye, and low on purpose: it should be felt more than seen.
/// </summary>
/// <param name="Way">Metres that the landscape passes by while the shutter is open.</param>
/// <param name="Longest">The longest way on the screen, as a share of its width, however close something is.</param>
public readonly record struct Shutter(double Way, double Longest)
{
    /// <summary>m/s. Up to this speed there is no blur at all (120 km/h).</summary>
    public const double From = 120 / 3.6;
    /// <summary>m/s. From this speed on it is as strong as the setting allows (200 km/h).</summary>
    public const double Full = 200 / 3.6;

    private const double FullTime = 1 / 800.0; // s
    private const double FullLongest = 0.005;

    /// <summary>Whether there is anything to blur.</summary>
    public bool IsOpen => Way > 0;

    /// <param name="percent">The setting of the player, from 0 to 100.</param>
    /// <param name="speed">Of the train in m/s, forwards or backwards.</param>
    public static Shutter Of(int percent, double speed)
    {
        var share = Math.Clamp(percent, 0, 100) / 100.0 * Math.Clamp((Math.Abs(speed) - From) / (Full - From), 0, 1);
        return new(share * FullTime * Math.Abs(speed), share * FullLongest);
    }
}
