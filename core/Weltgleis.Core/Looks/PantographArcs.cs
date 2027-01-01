namespace Weltgleis.Core.Looks;

/// <summary>
/// When an arc burns between one pantograph and the wire, for the looks only. A clean and dry wire gives hardly any. An arc needs a current
/// and a moment without contact, and the simulation knows two reasons for that: a strip that leaves an uneven wire for some milliseconds,
/// which is rare and grows with speed and current, and a wire that ends while the motors still work. Frost would be a third one, but
/// there is no weather yet. Nor can pantographs be raised and lowered yet.
/// </summary>
/// <remarks>
/// How often: on six runs at 250 km/h over the line from Manjong to Gangneung, about 120 km, there were 6 arcs of at least 10 ms on average, so one in
/// about 290 s, at a current of about 108 A under 25 kV. The longest one reported lasted 17 ms. There were ten times as many of 5 to 10 ms, which nobody sees in daylight.
/// Source: Y. S. Park and others, Transactions of the Korean Institute of Electrical Engineers 67 (2018), pages 976 to 980, table 3,
/// https://koreascience.kr/article/JAKO201822262291601.pdf. How it falls with less speed and current is an estimate.
/// That ice and an interrupted current make arcs: https://www.avantiwestcoast.co.uk/about-our-trains/railfans/electricity-and-pantographs.
/// </remarks>
/// <param name="random">Decides when and how strong. The same numbers give the same arcs, whatever the length of the steps.</param>
public sealed class PantographArcs(Random random)
{
    private const double MeasuredEvery = 290;      // s between arcs at the measured speed and power
    private const double MeasuredSpeed = 250 / 3.6; // m/s
    private const double MeasuredPower = 108 * 25e3; // W
    private const double MostLoad = 2;              // more power than twice the measured one changes nothing (estimate)
    private const double LeastPower = 200e3;        // W, less current does not keep an arc burning that can be seen (estimate)
    private const double Follower = 2;              // times as many for a pantograph behind another one: the wire still swings (estimate)
    private const double FullBreak = 4e6;           // W that make the brightest arc where a wire ends (estimate)

    private double _wait = Wait(random); // share of the time to the next arc that is left, 1 on average
    private double _left;                // s that the arc still burns
    private double _power;               // W through the wire before this step, 0 without a wire

    /// <summary>How bright the arc is that burns now, from 0 for none to 1. Most are weak; only the end of a wire gives a bright one.</summary>
    public double Strength { get; private set; }

    /// <param name="speed">Of the train, in m/s.</param>
    /// <param name="power">Through the pantograph in W, whichever way it flows.</param>
    /// <param name="wired">Whether there is a wire above the vehicle.</param>
    /// <param name="follows">Whether another raised pantograph of the train runs ahead of this one.</param>
    public void Advance(double seconds, double speed, double power, bool wired, bool follows = false)
    {
        // An arc is there for at least one step, however short it is, so that it can be seen.
        _left -= seconds;
        if (_left <= 0) Strength = 0;

        if (!wired && _power >= LeastPower) Burn(0.5 + 0.5 * Math.Min(_power / FullBreak, 1), 0.08, 0.2);
        else if (wired)
        {
            _wait -= seconds * Rate(speed, power) * (follows ? Follower : 1);
            if (_wait <= 0)
            {
                // Longer than in reality, where it would be over between two pictures.
                Burn(0.1 + 0.25 * random.NextDouble(), 0.01, 0.035);
                _wait += Wait(random);
            }
        }
        _power = wired ? power : 0;
    }

    /// <summary>Arcs for each second on a dry wire without gaps.</summary>
    public static double Rate(double speed, double power)
    {
        if (power < LeastPower) return 0;
        var fast = speed / MeasuredSpeed;
        return fast * fast * Math.Min(power / MeasuredPower, MostLoad) / MeasuredEvery;
    }

    private void Burn(double strength, double shortest, double longest) =>
        (Strength, _left) = (strength, shortest + (longest - shortest) * random.NextDouble());

    private static double Wait(Random random) => -Math.Log(1 - random.NextDouble());
}
