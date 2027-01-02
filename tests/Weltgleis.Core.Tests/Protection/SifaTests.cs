using Weltgleis.Core.Protection;
using Weltgleis.Protection.Germany;

namespace Weltgleis.Core.Tests.Protection;

/// <summary>Times after UIC 641, see docs/train-protection.md.</summary>
public class SifaTests
{
    private const double Running = 20; // m/s

    private static void Run(Sifa sifa, double seconds, double speed = Running, bool leverAtZero = false)
    {
        for (var i = 0; i < Math.Round(seconds / 0.01); i++) sifa.Step(0.01, speed, leverAtZero);
    }

    private static void Press(Sifa sifa, double speed = Running, bool leverAtZero = false)
    {
        sifa.Pedal = true;
        Run(sifa, 0.2, speed, leverAtZero);
        sifa.Pedal = false;
        Run(sifa, 0.01, speed, leverAtZero);
    }

    [Theory]
    [InlineData(29.9, false, false, false)]
    [InlineData(30.1, true, false, false)]
    [InlineData(32.4, true, false, false)]
    [InlineData(32.6, true, true, false)]
    [InlineData(34.9, true, true, false)]
    [InlineData(35.1, true, true, true)]
    public void LampThenToneThenBrake(double after, bool lamp, bool tone, bool brakes)
    {
        var sifa = new Sifa();
        Run(sifa, after);
        Assert.Equal((lamp, tone, brakes), (sifa.Lamp, sifa.Tone, sifa.Brakes));
    }

    [Theory]
    [InlineData(10)]
    [InlineData(31)]
    [InlineData(34)]
    public void ASignOfLifeStartsTheTimeAgain(double after)
    {
        var sifa = new Sifa();
        Run(sifa, after);
        Press(sifa);
        Assert.Equal((false, false), (sifa.Lamp, sifa.Tone));
        Run(sifa, 29.5);
        Assert.False(sifa.Lamp);
        Run(sifa, 0.5);
        Assert.True(sifa.Lamp);
    }

    [Fact]
    public void APedalThatIsHeldDownIsNoSignOfLife()
    {
        var sifa = new Sifa { Pedal = true };
        Run(sifa, 36);
        Assert.True(sifa.Brakes);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2.9 / 3.6)]
    public void AStandingTrainIsNotWatched(double speed)
    {
        var sifa = new Sifa();
        Run(sifa, 100, speed);
        Assert.False(sifa.Lamp);
    }

    [Fact]
    public void AfterTheBrakeTheLeverHasToBeAtZero()
    {
        var sifa = new Sifa();
        Run(sifa, 36);
        Press(sifa);
        Assert.True(sifa.Brakes);
        Run(sifa, 5, 0);
        Assert.True(sifa.Brakes); // standing still is not enough
        Press(sifa, 0, leverAtZero: true);
        Assert.Equal((false, false, false), (sifa.Brakes, sifa.Tone, sifa.Lamp));
    }

    [Fact]
    public void ItSaysWhatToDo()
    {
        var sifa = new Sifa();
        Assert.Null(sifa.Notice);
        Run(sifa, 31);
        Assert.Equal((ProtectionAction.Alive, false), (sifa.Notice!.Action, sifa.Notice.Urgent));
        Run(sifa, 5);
        Assert.True(sifa.Notice!.Urgent);
        Assert.Contains("lever", sifa.Notice.Advice);
    }
}
