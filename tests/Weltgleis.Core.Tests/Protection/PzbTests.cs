using Weltgleis.Core.Protection;
using Weltgleis.Protection.Germany;
using static Weltgleis.Protection.Germany.Magnet;
using static Weltgleis.Protection.Germany.PzbType;

namespace Weltgleis.Core.Tests.Protection;

/// <summary>All numbers are those of Ril 483.0101 of DB InfraGO, see docs/train-protection.md.</summary>
public class PzbTests
{
    /// <summary>A train that runs exactly as fast as the test says.</summary>
    private sealed class Ride
    {
        public Ride(PzbType type, double speed = 0, double vehicle = 0, bool start = false)
        {
            Pzb = new(type, vehicle / 3.6);
            // Past the start of the journey, so that only the magnets of the test count.
            Speed = 40;
            if (!start) Metres(551);
            Speed = speed;
            Step(0.01, 0);
        }

        public Pzb Pzb { get; }
        public double Speed { get; set; } // km/h
        public double Limit => Pzb.SupervisedSpeed * 3.6 ?? double.PositiveInfinity;

        private void Step(double seconds, double metres) => Pzb.Step(seconds, metres, Speed / 3.6, true);

        public void Seconds(double seconds)
        {
            for (var i = 0; i < Math.Round(seconds / 0.01); i++) Step(0.01, Speed / 3.6 * 0.01);
        }

        public void Metres(double metres)
        {
            if (Speed == 0) throw new InvalidOperationException("A train that stands gets nowhere.");
            var steps = Math.Ceiling(metres / (Speed / 3.6 * 0.01));
            for (var i = 0; i < steps; i++) Step(0.01, metres / steps);
        }

        /// <summary>Time passes, but the train stays where it is.</summary>
        public void Wait(double seconds)
        {
            var then = Speed;
            Speed = 0;
            Seconds(seconds);
            Speed = then;
        }

        public void Pass(Magnet magnet, bool acknowledge = true)
        {
            Pzb.Pass(magnet);
            if (acknowledge && magnet == Hz1000) Press(ProtectionAction.Acknowledge);
        }

        public void Press(ProtectionAction button, double seconds = 0.3)
        {
            Set(button, true);
            Seconds(seconds);
            Set(button, false);
            Step(0.01, 0);
        }

        public void Set(ProtectionAction button, bool pressed)
        {
            if (button == ProtectionAction.Acknowledge) Pzb.Acknowledge = pressed;
            if (button == ProtectionAction.Release) Pzb.Release = pressed;
            if (button == ProtectionAction.Override) Pzb.Override = pressed;
        }

        /// <summary>Which lamps are lit at some time within two seconds, and which all the time.</summary>
        public (string Sometimes, string Always) Lamps()
        {
            var (sometimes, always) = (new HashSet<string>(), new HashSet<string>(["55", "70", "85", "40", "500", "1000"]));
            var then = Speed;
            for (var i = 0; i < 20; i++)
            {
                Pzb.Step(0.1, 0, Speed / 3.6, true);
                string[] lit = [.. Lit()];
                sometimes.UnionWith(lit);
                always.IntersectWith(lit);
            }
            Speed = then;
            return (string.Join(' ', sometimes.Order()), string.Join(' ', always.Order()));
        }

        private IEnumerable<string> Lit()
        {
            if (Pzb.LampOf(U)) yield return "55";
            if (Pzb.LampOf(M)) yield return "70";
            if (Pzb.LampOf(O)) yield return "85";
            if (Pzb.LampOverride) yield return "40";
            if (Pzb.Lamp500) yield return "500";
            if (Pzb.Lamp1000) yield return "1000";
        }
    }

    [Theory]
    [InlineData(50, U)]
    [InlineData(65.9, U)]
    [InlineData(66, M)]
    [InlineData(110.9, M)]
    [InlineData(111, O)]
    [InlineData(200, O)]
    public void TheTypeFollowsFromTheBrakedWeight(double percentage, PzbType type)
    {
        Assert.Equal(type, Pzb.TypeOf(percentage, slowBrake: false));
        Assert.Equal(U, Pzb.TypeOf(percentage, slowBrake: true));
    }

    // ---- 1000 Hz

    [Theory]
    [InlineData(O, 0, 165)]
    [InlineData(O, 2.5, 165)]
    [InlineData(O, 12.75, 125)] // halfway between 2.5 and 23 s
    [InlineData(O, 23, 85)]
    [InlineData(O, 30, 85)]
    [InlineData(M, 2.5, 125)]
    [InlineData(M, 15.75, 97.5)]
    [InlineData(M, 29, 70)]
    [InlineData(U, 2.5, 105)]
    [InlineData(U, 20.25, 80)]
    [InlineData(U, 38, 55)]
    [InlineData(U, 60, 55)]
    public void TheLimitFallsWithTimeAfterA1000HzMagnet(PzbType type, double after, double limit)
    {
        var ride = new Ride(type, 20);
        ride.Pzb.Pass(Hz1000);
        ride.Set(ProtectionAction.Acknowledge, true);
        ride.Seconds(after);
        Assert.Equal(limit, ride.Limit, 0.1);
    }

    [Theory]
    [InlineData(O, 85)]
    [InlineData(M, 70)]
    [InlineData(U, 55)]
    public void After700MetresTheFinalLimitAppliesInAnyCase(PzbType type, double limit)
    {
        // 700 m in 20 s, when the limit would still be falling.
        var ride = new Ride(type);
        ride.Pass(Hz1000);
        for (var i = 0; i < 2000; i++) ride.Pzb.Step(0.01, 0.3495, 40 / 3.6, true);
        Assert.True(ride.Limit > limit + 5);
        for (var i = 0; i < 10; i++) ride.Pzb.Step(0.01, 0.3495, 40 / 3.6, true);
        Assert.Equal(limit, ride.Limit, 0.01);
    }

    [Fact]
    public void A1000HzMagnetIsForgottenAfter1250Metres()
    {
        var ride = new Ride(O, 80);
        ride.Pass(Hz1000);
        ride.Metres(1242);
        Assert.Equal(85, ride.Limit, 0.01);
        ride.Metres(10);
        Assert.Equal(double.PositiveInfinity, ride.Limit);
        Assert.Equal(PzbBraking.None, ride.Pzb.Braking);
    }

    [Theory]
    [InlineData(O, 160, 3.78)] // the limit falls to 160 km/h in 2.5 + 20.5 * 5 / 80 s
    [InlineData(O, 140, 8.91)]
    [InlineData(M, 120, 4.91)]
    [InlineData(M, 100, 14.55)]
    [InlineData(U, 100, 6.05)]
    public void AConstantSpeedMeetsTheFallingLimit(PzbType type, double speed, double after)
    {
        var ride = new Ride(type, speed);
        ride.Pass(Hz1000);
        var seconds = 0.3;
        for (; ride.Pzb.Braking == PzbBraking.None && seconds < 60; seconds += 0.01) ride.Seconds(0.01);
        Assert.Equal(PzbBraking.TooFast, ride.Pzb.Braking);
        Assert.Equal(after, seconds, 0.05);
    }

    [Theory]
    [InlineData(O, 160, 85, 1.2)] // the last speed is due after 700 m, so this train really has to brake
    [InlineData(M, 120, 70, 0.6)]
    [InlineData(U, 100, 55, 0.5)]
    public void WhoBrakesInTimeStaysBelowTheLimit(PzbType type, double from, double to, double deceleration)
    {
        // From the top speed of the type, two seconds after the magnet, to a little under the final limit.
        var ride = new Ride(type, from);
        ride.Pass(Hz1000);
        ride.Seconds(1.7);
        for (var i = 0; i < 6000 && ride.Speed > to - 3; i++)
        {
            ride.Speed -= deceleration * 3.6 * 0.01;
            ride.Seconds(0.01);
        }
        ride.Metres(300);
        Assert.Equal(PzbBraking.None, ride.Pzb.Braking);
    }

    [Theory]
    [InlineData(3.9, PzbBraking.None)]
    [InlineData(4.1, PzbBraking.NotAcknowledged)]
    public void TheDriverHasFourSecondsToAcknowledge(double after, PzbBraking expected)
    {
        var ride = new Ride(O, 60);
        ride.Pass(Hz1000, acknowledge: false);
        ride.Seconds(after);
        ride.Press(ProtectionAction.Acknowledge);
        ride.Seconds(5);
        Assert.Equal(expected, ride.Pzb.Braking);
    }

    [Fact]
    public void AButtonThatIsHeldBeforeTheMagnetAcknowledgesNothing()
    {
        var ride = new Ride(O, 60);
        ride.Set(ProtectionAction.Acknowledge, true);
        ride.Seconds(1);
        ride.Pzb.Pass(Hz1000);
        ride.Seconds(4.1);
        Assert.Equal(PzbBraking.NotAcknowledged, ride.Pzb.Braking);
    }

    [Theory]
    [InlineData(14, 85)]
    [InlineData(15.5, 45)]
    public void WhoStandsFor15SecondsIsRestrictedTo45(double stand, double limit)
    {
        var ride = new Ride(O, 60);
        ride.Pass(Hz1000);
        ride.Metres(800);
        ride.Wait(stand);
        Assert.Equal(limit, ride.Limit, 0.01);
    }

    [Fact]
    public void TheHornAnswersTheButtonAndNotTheMagnet()
    {
        var ride = new Ride(O, 60);
        ride.Pass(Hz1000, acknowledge: false);
        ride.Seconds(1);
        Assert.False(ride.Pzb.Horn);
        ride.Set(ProtectionAction.Acknowledge, true);
        ride.Seconds(1);
        Assert.True(ride.Pzb.Horn);
        ride.Set(ProtectionAction.Acknowledge, false);
        ride.Seconds(0.01);
        Assert.False(ride.Pzb.Horn);
    }

    // ---- Frei

    [Theory]
    [InlineData(690, 85)]
    [InlineData(710, double.PositiveInfinity)]
    public void TheDriverCanLetGoAfter700Metres(double after, double limit)
    {
        var ride = new Ride(O, 80);
        ride.Pass(Hz1000);
        ride.Metres(after - 0.3 * 80 / 3.6);
        ride.Press(ProtectionAction.Release, 0.1);
        Assert.Equal(limit, ride.Limit, 0.01);
    }

    [Fact]
    public void WhoLetsGoBeforeA500HzMagnetIsStopped()
    {
        var ride = new Ride(O, 40);
        ride.Pass(Hz1000);
        ride.Metres(800);
        ride.Press(ProtectionAction.Release);
        ride.Metres(100);
        ride.Pass(Hz500);
        Assert.Equal(PzbBraking.ReleasedTooEarly, ride.Pzb.Braking);
        Assert.Equal(45, ride.Limit, 0.5); // the restricted limit after a 500 Hz magnet
    }

    [Fact]
    public void AfterTheBackgroundEndedA500HzMagnetIsOrdinary()
    {
        var ride = new Ride(O, 40);
        ride.Pass(Hz1000);
        ride.Metres(800);
        ride.Press(ProtectionAction.Release);
        ride.Metres(460);
        ride.Pass(Hz500);
        Assert.Equal(PzbBraking.None, ride.Pzb.Braking);
        Assert.Equal(65, ride.Limit, 0.5);
    }

    // ---- 500 Hz

    [Theory]
    [InlineData(O, 0, 65)]
    [InlineData(O, 76.5, 55)]
    [InlineData(O, 153, 45)]
    [InlineData(O, 249, 45)]
    [InlineData(M, 0, 50)]
    [InlineData(M, 76.5, 42.5)]
    [InlineData(M, 153, 35)]
    [InlineData(M, 249, 35)]
    [InlineData(U, 0, 40)]
    [InlineData(U, 76.5, 32.5)]
    [InlineData(U, 153, 25)]
    [InlineData(U, 249, 25)]
    [InlineData(U, 251, double.PositiveInfinity)]
    public void TheLimitFallsWithDistanceAfterA500HzMagnet(PzbType type, double after, double limit)
    {
        var ride = new Ride(type, 24);
        ride.Pass(Hz500);
        // Fast enough not to be restricted: 24 km/h are below 30 at the start, so the seconds are left out.
        for (var i = 0; i < 100; i++) ride.Pzb.Step(0.01, after / 100, 24 / 3.6, true);
        Assert.Equal(limit, ride.Limit, 0.01);
    }

    [Theory]
    [InlineData(O, 15, 45, 25, 200)] // after 15 s the falling 30 km/h are still at 22
    [InlineData(M, 9, 25, 25, 200)]
    [InlineData(U, 9, 25, 25, 200)]
    public void WhoCreepsAfterA500HzMagnetIsRestricted(PzbType type, double speed, double first, double last, double length)
    {
        var ride = new Ride(type, speed);
        ride.Pass(Hz500);
        ride.Seconds(15.1);
        var at = speed / 3.6 * 15.1;
        Assert.InRange(at, 1, 100);
        Assert.Equal(double.Lerp(first, last, at / 153), ride.Limit, 0.1);
        ride.Metres(length - at - 2);
        Assert.Equal(last, ride.Limit, 0.01);
        ride.Metres(3);
        Assert.Equal(double.PositiveInfinity, ride.Limit);
        Assert.True(ride.Pzb.Horn); // for one second
        ride.Seconds(1.1);
        Assert.False(ride.Pzb.Horn);
    }

    [Fact]
    public void RestrictedLaterTheEndIsAt250Metres()
    {
        var ride = new Ride(O, 40);
        ride.Pass(Hz500);
        ride.Metres(120);
        ride.Wait(15.1);
        Assert.Equal(double.Lerp(45, 25, 120 / 153.0), ride.Limit, 0.01);
        ride.Speed = 20;
        ride.Metres(129);
        Assert.Equal(25, ride.Limit, 0.01);
        ride.Metres(2);
        Assert.Equal(double.PositiveInfinity, ride.Limit);
    }

    [Fact]
    public void After500HzThe1000HzMagnetCountsAgain()
    {
        var ride = new Ride(O, 44);
        ride.Pass(Hz1000);
        ride.Metres(900);
        ride.Pass(Hz500);
        Assert.Equal(65, ride.Limit, 0.5);
        ride.Metres(251);
        Assert.Equal(85, ride.Limit, 0.01);
        ride.Metres(110);
        Assert.Equal(double.PositiveInfinity, ride.Limit);
    }

    [Fact]
    public void ARestrictionAt500HzReachesThe1000HzMagnetToo()
    {
        var ride = new Ride(O, 44);
        ride.Pass(Hz1000);
        ride.Metres(900);
        ride.Pass(Hz500);
        ride.Metres(50);
        ride.Wait(16);
        ride.Speed = 24;
        ride.Metres(151);
        Assert.Equal(45, ride.Limit, 0.01);
    }

    [Fact]
    public void AnotherOneWhile500HzIsActiveIsIgnored()
    {
        var ride = new Ride(O, 40);
        ride.Pass(Hz500);
        ride.Metres(153);
        ride.Pass(Hz500);
        Assert.Equal(45, ride.Limit, 0.01);
    }

    [Fact]
    public void NobodyLetsGoOf500Hz()
    {
        var ride = new Ride(O, 40);
        ride.Pass(Hz1000);
        ride.Metres(800);
        ride.Pass(Hz500);
        ride.Metres(50);
        ride.Press(ProtectionAction.Release);
        Assert.True(ride.Limit < 65);
        Assert.False(ride.Pzb.Horn);
    }

    // ---- Several 1000 Hz magnets

    [Fact]
    public void ASecondMagnetWaitsUntilTheFirstIs700MetresAway()
    {
        var ride = new Ride(O, 80);
        ride.Pass(Hz1000);
        ride.Metres(200); // 9 s
        ride.Pass(Hz1000);
        Assert.True(ride.Limit > 100);
        ride.Metres(900); // the first is 1100 m away, the second 900 m
        Assert.Equal(85, ride.Limit, 0.01);
        ride.Metres(300); // the first has ended
        Assert.Equal(85, ride.Limit, 0.01);
        ride.Metres(60);
        Assert.Equal(double.PositiveInfinity, ride.Limit);
    }

    [Theory]
    [InlineData(O, 85)]
    [InlineData(M, 70)]
    [InlineData(U, 55)]
    public void AfterLettingGoASecondMagnetAllowsOnlyTheFinalSpeed(PzbType type, double limit)
    {
        var ride = new Ride(type, 50);
        ride.Pass(Hz1000);
        ride.Metres(800);
        ride.Press(ProtectionAction.Release);
        Assert.Equal(double.PositiveInfinity, ride.Limit);
        ride.Pass(Hz1000);
        Assert.Equal(limit, ride.Limit, 0.01);
        ride.Metres(600);
        ride.Press(ProtectionAction.Release);
        Assert.Equal(limit, ride.Limit, 0.01); // the second one is not 700 m away
    }

    [Fact]
    public void ARestrictedMagnetOutlastsTheSecondOne()
    {
        var ride = new Ride(O, 40);
        ride.Pass(Hz1000);
        ride.Metres(300);
        ride.Wait(16);
        Assert.Equal(45, ride.Limit, 0.01);
        ride.Pass(Hz1000);
        ride.Metres(940);
        Assert.Equal(45, ride.Limit, 0.01);
        ride.Metres(20);
        Assert.Equal(85, ride.Limit, 0.01);
    }

    [Fact]
    public void AnAcknowledgementInBetweenInterruptsTheYellowLamp()
    {
        var ride = new Ride(O, 60);
        ride.Pass(Hz1000);
        ride.Metres(200);
        Assert.True(ride.Pzb.Lamp1000);
        ride.Pass(Hz1000);
        Assert.False(ride.Pzb.Lamp1000);
        ride.Seconds(0.3);
        Assert.True(ride.Pzb.Lamp1000);
    }

    // ---- Start of the journey

    [Theory]
    [InlineData(548, 45)]
    [InlineData(551, double.PositiveInfinity)]
    public void TheFirst550MetresAllow45(double after, double limit)
    {
        var ride = new Ride(O, 40, start: true);
        ride.Metres(after);
        Assert.Equal(limit, ride.Limit);
    }

    [Fact]
    public void TheDriverCanLetGoOfTheStartAtOnce()
    {
        var ride = new Ride(O, 20, start: true);
        ride.Press(ProtectionAction.Release);
        Assert.Equal(double.PositiveInfinity, ride.Limit);
        ride.Metres(300);
        ride.Pass(Hz500);
        Assert.Equal(PzbBraking.ReleasedTooEarly, ride.Pzb.Braking);
    }

    [Fact]
    public void A500HzMagnetInTheStartIsRestrictedAtOnce()
    {
        var ride = new Ride(O, 30, start: true);
        ride.Metres(100);
        ride.Pass(Hz500);
        Assert.Equal(PzbBraking.None, ride.Pzb.Braking);
        ride.Speed = 24;
        ride.Metres(199);
        Assert.Equal(25, ride.Limit, 0.01);
        ride.Metres(2);
        Assert.Equal(45, ride.Limit, 0.01); // the start goes on
    }

    [Theory]
    [InlineData(false, 45)]
    [InlineData(true, 85)]
    public void A1000HzMagnetInTheStart(bool released, double limit)
    {
        var ride = new Ride(O, 40, start: true);
        ride.Metres(50);
        if (released) ride.Press(ProtectionAction.Release);
        ride.Pass(Hz1000);
        Assert.Equal(limit, ride.Limit, 0.01);
        ride.Metres(500);
        Assert.Equal(85, ride.Limit, 0.01);
    }

    [Fact]
    public void ChangingTheDirectionStartsAgain()
    {
        var ride = new Ride(O, 40);
        Assert.Equal(double.PositiveInfinity, ride.Limit);
        ride.Pzb.Step(0.01, 0, 0, false);
        Assert.Null(ride.Pzb.SupervisedSpeed);
        Assert.Equal(("", ""), (ride.Pzb.Lamp1000 ? "on" : "", ride.Pzb.LampOf(O) ? "on" : ""));
        ride.Pzb.Step(0.01, 0, 0, true);
        Assert.Equal(45, ride.Limit, 0.01);
    }

    // ---- 2000 Hz

    [Fact]
    public void ASignalAtStopStopsTheTrain()
    {
        var ride = new Ride(O, 30);
        ride.Pass(Hz2000);
        Assert.Equal(PzbBraking.PassedStop, ride.Pzb.Braking);
        Assert.True(ride.Pzb.Horn);
    }

    [Theory]
    [InlineData(40, PzbBraking.None)]
    [InlineData(46, PzbBraking.TooFast)]
    public void WithAnOrderTheTrainPassesAtUpTo45(double speed, PzbBraking expected)
    {
        var ride = new Ride(O, speed);
        ride.Set(ProtectionAction.Override, true);
        ride.Seconds(1);
        ride.Pass(Hz2000);
        ride.Seconds(1);
        Assert.Equal(expected, ride.Pzb.Braking);
        if (expected != PzbBraking.None) return;
        Assert.Equal(("40 85", "40 85", true), (ride.Lamps().Sometimes, ride.Lamps().Always, ride.Pzb.Horn));
        ride.Set(ProtectionAction.Override, false);
        ride.Seconds(0.1);
        Assert.Equal((double.PositiveInfinity, false), (ride.Limit, ride.Pzb.LampOverride));
    }

    // ---- The brake

    [Fact]
    public void TheBrakeLetsGoBelow30WithTheReleaseButton()
    {
        var ride = new Ride(O, 60);
        ride.Pass(Hz2000);
        ride.Seconds(10);
        ride.Press(ProtectionAction.Release);
        Assert.Equal(PzbBraking.PassedStop, ride.Pzb.Braking); // too fast
        ride.Speed = 29;
        ride.Seconds(1);
        ride.Press(ProtectionAction.Release);
        Assert.Equal(PzbBraking.None, ride.Pzb.Braking);
        Assert.False(ride.Pzb.Horn);
    }

    [Fact]
    public void ABrakeCannotBeReleasedAtOnce()
    {
        var ride = new Ride(O, 20);
        ride.Pass(Hz2000);
        ride.Press(ProtectionAction.Release);
        Assert.Equal(PzbBraking.PassedStop, ride.Pzb.Braking);
        ride.Press(ProtectionAction.Release, 4); // but it is enough to hold the button
        Assert.Equal(PzbBraking.None, ride.Pzb.Braking);
    }

    [Fact]
    public void WhoDoesNotStopAfterwardsIsBrakedAgain()
    {
        var ride = new Ride(O, 28);
        ride.Pass(Hz2000);
        ride.Press(ProtectionAction.Release, 4);
        ride.Seconds(10);
        Assert.Equal(PzbBraking.None, ride.Pzb.Braking);
        ride.Seconds(2);
        Assert.NotEqual(PzbBraking.None, ride.Pzb.Braking);
        ride.Press(ProtectionAction.Release, 4);
        Assert.NotEqual(PzbBraking.None, ride.Pzb.Braking); // now only at a stand
        ride.Speed = 0;
        ride.Press(ProtectionAction.Release);
        Assert.Equal(PzbBraking.None, ride.Pzb.Braking);
    }

    [Fact]
    public void WhoStopsAfterwardsIsLeftAlone()
    {
        var ride = new Ride(O, 28);
        ride.Pass(Hz2000);
        ride.Press(ProtectionAction.Release, 4);
        ride.Wait(1);
        ride.Seconds(30);
        Assert.Equal(PzbBraking.None, ride.Pzb.Braking);
    }

    [Fact]
    public void AMissedAcknowledgementLeavesTheRestrictedLimit()
    {
        var ride = new Ride(O, 60);
        ride.Pass(Hz1000, acknowledge: false);
        ride.Seconds(5);
        ride.Wait(3);
        ride.Speed = 0;
        ride.Press(ProtectionAction.Release);
        Assert.Equal((PzbBraking.None, 45), (ride.Pzb.Braking, Math.Round(ride.Limit)));
    }

    [Theory]
    [InlineData(O, 0, 165)]
    [InlineData(M, 0, 125)]
    [InlineData(U, 0, 105)]
    [InlineData(O, 140, 145)]
    [InlineData(M, 140, 125)]
    public void WithoutMagnetsTheTypeAndTheVehicleSetTheLimit(PzbType type, double vehicle, double limit)
    {
        var ride = new Ride(type, limit - 1, vehicle);
        ride.Seconds(20);
        Assert.Equal((false, PzbBraking.None), (ride.Pzb.TooFastWarning, ride.Pzb.Braking));
        ride.Speed = limit + 1;
        ride.Seconds(1);
        Assert.Equal((true, PzbBraking.None), (ride.Pzb.TooFastWarning, ride.Pzb.Braking));
        ride.Seconds(7);
        Assert.Equal(PzbBraking.TopSpeed, ride.Pzb.Braking);
        ride.Speed = limit - 1;
        ride.Seconds(0.1);
        Assert.Equal(PzbBraking.None, ride.Pzb.Braking); // by itself
    }

    // ---- Lamps, after the pictures in Ril 483.0101A02 for the plain block of lamps

    [Theory]
    [InlineData(U, "55")]
    [InlineData(M, "70")]
    [InlineData(O, "85")]
    public void TheLampOfTheTypeIsOnAndBlinksAfterA1000HzMagnet(PzbType type, string lamp)
    {
        var ride = new Ride(type, 50);
        Assert.Equal((lamp, lamp), ride.Lamps());
        ride.Pass(Hz1000);
        Assert.Equal(("1000 " + lamp, "1000"), ride.Lamps());
        ride.Metres(700);
        Assert.Equal((lamp, ""), ride.Lamps());
        ride.Press(ProtectionAction.Release);
        Assert.Equal((lamp, lamp), ride.Lamps());
    }

    [Theory]
    [InlineData(U)]
    [InlineData(M)]
    [InlineData(O)]
    public void TwoLampsTakeTurnsWhileRestricted(PzbType type)
    {
        var ride = new Ride(type, 30, start: true);
        Assert.Equal(("70 85", ""), ride.Lamps());
        ride.Metres(551);
        ride.Pass(Hz1000);
        ride.Wait(16);
        Assert.Equal(("1000 70 85", "1000"), ride.Lamps());
    }

    [Fact]
    public void TheRedLampBelongsTo500Hz()
    {
        var ride = new Ride(M, 30);
        ride.Pass(Hz500);
        Assert.Equal(("500 70", "500 70"), ride.Lamps());
        ride.Wait(16);
        ride.Speed = 20;
        Assert.Equal(("500 70 85", "500"), ride.Lamps());
    }

    [Fact]
    public void WhileBrakingOnlyRedAndYellowBlink()
    {
        var ride = new Ride(M, 30);
        ride.Pass(Hz2000);
        Assert.Equal(("1000 500", ""), ride.Lamps());
    }

    [Fact]
    public void TheFirstMetresAt5KmhShowNothingSpecial() => Assert.Equal(("85", "85"), new Ride(O, 4, start: true).Lamps());

    [Fact]
    public void ItSaysWhyItBrakesAndWhatToDo()
    {
        var ride = new Ride(O, 80);
        ride.Pass(Hz1000, acknowledge: false);
        Assert.Equal(ProtectionAction.Acknowledge, ride.Pzb.Notice!.Action);
        ride.Seconds(5);
        Assert.Contains("acknowledged", ride.Pzb.Notice!.Text);
        Assert.Null(ride.Pzb.Notice.Action);
        ride.Speed = 20;
        ride.Seconds(1);
        Assert.Equal(ProtectionAction.Release, ride.Pzb.Notice!.Action);
    }
}
