using RealisticBrakes.Core;

namespace RealisticBrakes.Core.Tests;

 public class ShoeFrictionTests
{
    private const double Kmh = 1 / 3.6;

    [Theory]
    [InlineData(0, 0.27)]
    [InlineData(20, 0.15)]
    [InlineData(40, 0.105)]
    [InlineData(60, 0.09)]
    [InlineData(100, 0.09)]
    [InlineData(200, 0.09)]
    public void FrictionFollowsTheSource(double kmh, double friction) => Assert.Equal(friction, ShoeFriction.At(kmh * Kmh), 6);

    // The distance to stop from a speed, as a share of the game's at the same force.
    private static double Distance(double kmh)
    {
        const double step = 1e-3;
        double distance = 0, flat = 0;
        for (var v = step / 2; v < kmh * Kmh; v += step)
        {
            distance += v * step / (ShoeFriction.At(v) / ShoeFriction.Reference);
            flat += v * step;
        }
        return distance / flat;
    }

    [Fact]
    public void AStopFrom50IsAsLongAsItWas()
    {
        Assert.InRange(Distance(50), 0.995, 1.005);
        Assert.InRange(Distance(25), 0.65, 0.8);
        Assert.InRange(Distance(80), 1.15, 1.25);
    }

    [Fact]
    public void TheGripOnlyRisesAsTheTrainSlows()
    {
        for (var kmh = 1; kmh < 150; kmh++)
            Assert.True(ShoeFriction.Factor((kmh - 1) * Kmh) >= ShoeFriction.Factor(kmh * Kmh));
        Assert.Equal(ShoeFriction.Factor(10), ShoeFriction.Factor(-10));
    }

    [Fact]
    public void ASlidingWheelKeepsTheGamesForce()
    {
        Assert.Equal(1, ShoeFriction.Factor(2, 1));
        Assert.Equal(1, ShoeFriction.Factor(30, 1));
        Assert.InRange(ShoeFriction.Factor(2, 0.5), 1.01, ShoeFriction.Factor(2) - 0.01);
        Assert.InRange(ShoeFriction.Factor(30, 0.5), ShoeFriction.Factor(30) + 0.01, 0.99);
        // No step as a wheel only just starts to slide, wherever the speed stands against the curve's hundredths.
        for (var kmh = 0.0; kmh < 60; kmh += 0.01)
            Assert.InRange(ShoeFriction.Factor(kmh * Kmh) - ShoeFriction.Factor(kmh * Kmh, 0.0002), -0.0003, 0.0003);
    }

    [Theory]
    [InlineData(1, 0, 1.5, 1.5)]
    [InlineData(0.4, 0, 0.75, 0.75)]
    [InlineData(0, 1, 2.2, 1)] // The hand brake alone keeps the game's force.
    [InlineData(0.5, 1, 1.5, 1)] // The hand brake is still the greater.
    [InlineData(0.8, 1, 1.5, 1.2)] // The cylinder has overtaken it.
    [InlineData(1, 0.8, 0.75, 0.8)] // At speed the hand brake is over the cylinder's reduced force.
    [InlineData(0, 0, 2.2, 1)]
    public void OnlyTheCylindersShareFollowsTheShoes(double air, double hand, double friction, double multiplier) =>
        Assert.Equal(multiplier, ShoeFriction.ForceMultiplier(air, hand, friction), 6);

    [Fact]
    public void ARiggedCarsHandBrakeKeepsItsForceToo()
    {
        var hopper = new BrakeRigging(24000, 86000);
        var hand = hopper.ForceMultiplier(0, 1, 24000);
        Assert.Equal(hand, hopper.ForceMultiplier(0, 1, 24000, ShoeFriction.Factor(0)), 6);
        Assert.Equal(ShoeFriction.Factor(0), hopper.ForceMultiplier(1, 0, 86000, ShoeFriction.Factor(0)), 6);
    }
}
