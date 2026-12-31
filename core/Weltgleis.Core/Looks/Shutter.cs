namespace Weltgleis.Core.Looks;

/// <summary>
/// How far motion blurs the picture, like the shutter of a camera that stays open for a certain time. It depends on this time and not on
/// how many pictures the computer draws, so that a slow computer does not blur more than a fast one. All numbers are chosen by eye.
/// </summary>
/// <param name="Exposure">Seconds for which the shutter is open. What passes by is blurred along the way that it takes in this time.</param>
/// <param name="Longest">The longest such way, as a share of the width of the picture.</param>
/// <param name="LongestTurn">The same for the part that comes from the player who looks around.</param>
public readonly record struct Shutter(double Exposure, double Longest, double LongestTurn)
{
    // Full strength is about what a film camera does: 1/48 s, half of the time of one picture.
    private const double FullExposure = 1 / 48.0;
    private const double FullLongest = 0.045, FullLongestTurn = 0.01;

    /// <summary>
    /// How much of the motion counts that comes from the player who looks around. Whoever turns the view wants to see where it goes, and a
    /// hand turns it much faster than anything passes by.
    /// </summary>
    public const double Turning = 0.15;

    // s. After a longer pause there is no telling how anything moved in between, and shorter ones only make the numbers large.
    private const double ShortestPicture = 0.001, LongestPicture = 0.1;

    /// <param name="percent">The setting of the player, from 0 to 100.</param>
    public static Shutter Of(int percent)
    {
        var share = Math.Clamp(percent, 0, 100) / 100.0;
        return new(share * FullExposure, share * FullLongest, share * FullLongestTurn);
    }

    /// <summary>What the way since the last picture has to be multiplied by.</summary>
    /// <param name="picture">Seconds since the last picture.</param>
    public double Share(double picture) => Exposure / Math.Clamp(picture, ShortestPicture, LongestPicture);
}
