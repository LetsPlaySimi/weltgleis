using Weltgleis.Core.Units;

namespace Weltgleis.Core.Physics;

public enum RailCondition { Dry, Wet, Leaves }

/// <summary>How much force wheel and rail can transmit.</summary>
public static class Adhesion
{
    /// <summary>Curtius and Kniffler (1944): 0.161 + 7.5 / (v + 44), v in km/h.</summary>
    public static double CurtiusKniffler(double speed) =>
        0.161 + 7.5 / (SpeedConversion.ToKilometresPerHour(Math.Abs(speed)) + 44);

    /// <summary>Share of the dry adhesion that remains. The factors are estimates.</summary>
    public static double ConditionFactor(RailCondition condition, bool sanding)
    {
        var factor = condition switch
        {
            RailCondition.Wet => 0.7,
            RailCondition.Leaves => 0.35,
            _ => 1.0,
        };
        return sanding ? Math.Min(1.0, factor * 1.5) : factor;
    }
}
