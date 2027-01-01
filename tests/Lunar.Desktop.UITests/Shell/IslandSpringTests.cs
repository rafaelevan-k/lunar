using Lunar.Desktop.Shell;
using Xunit;

namespace Lunar.Desktop.UITests.Shell;

public sealed class IslandSpringTests
{
    private static IslandSpring At(double value, double target) => new(value) { Target = target };

    [Fact]
    public void OneLongStepLandsWhereManyShortOnesDo()
    {
        var slow = At(36, 320);
        var fast = At(36, 320);
        slow.Step(0.1, 0.38, 0.78);
        for (var i = 0; i < 100; i++)
            fast.Step(0.001, 0.38, 0.78);

        Assert.Equal(slow.Value, fast.Value, 6);
        Assert.Equal(slow.Speed, fast.Speed, 4);
    }

    [Theory]
    [InlineData(0.78, 1.5, 3)]
    [InlineData(0.95, 0, 0.1)]
    public void TheDampingDecidesHowFarItGoesPast(double damping, double least, double most)
    {
        var spring = At(0, 100);
        var highest = 0d;
        for (var i = 0; i < 2000; i++)
        {
            spring.Step(0.001, 0.38, damping);
            highest = Math.Max(highest, spring.Value);
        }

        Assert.InRange(highest - 100, least - 0.001, most);
        Assert.True(spring.IsSettled);
    }

    [Fact]
    public void ANewTargetKeepsValueAndSpeed()
    {
        var spring = At(36, 320);
        spring.Step(0.08, 0.38, 0.78);
        var (value, speed) = (spring.Value, spring.Speed);

        spring.Target = 36;

        Assert.Equal((value, speed), (spring.Value, spring.Speed));
        Assert.True(speed > 0);
        spring.Step(0.001, 0.38, 0.95);
        Assert.True(spring.Value > value); // it still moves on for a moment before it turns
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void NoTimeMeansNoMovement(double seconds)
    {
        var spring = At(36, 320);
        spring.Step(seconds, 0.38, 0.78);
        Assert.Equal(36, spring.Value);
    }

    [Fact]
    public void PlacingItStopsIt()
    {
        var spring = At(36, 320);
        spring.Step(0.05, 0.38, 0.78);
        spring.Place(100);
        Assert.Equal((100d, 0d, 100d), (spring.Value, spring.Speed, spring.Target));
        Assert.True(spring.IsSettled);
    }
}
