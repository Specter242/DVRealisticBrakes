using RealisticBrakes.Core;

namespace RealisticBrakes.Core.Tests;

 public class BrakeRiggingTests
{
    private const double Empty = 24000;
    private const double Loaded = 86000;
    private static readonly BrakeRigging Hopper = new(Empty, Loaded);

    /// <summary>The car's deceleration at full service, as a share of the game's (which is the same at any load).</summary>
    private static double Deceleration(double mass, LoadSetting setting)
    {
        var spec = new UicDistributorSpec { EmptyRatio = Hopper.EmptyRatio(3.8 * Air.Bar) };
        var cylinder = spec.MaximumCylinder * (setting == LoadSetting.Empty ? spec.EmptyRatio : 1);
        return BrakeRigging.StockBrakingFactor(cylinder) * Hopper.ForceShare(mass);
    }

    [Theory]
    [InlineData(24000, 86000)]
    [InlineData(15000, 95000)]
    [InlineData(30000, 60000)]
    public void AnEmptyCarBrakesInStepWithALoadedOneFromTheFirstStage(double emptyMass, double loadedMass)
    {
        // Tracker #473: scaled whole, the empty setting gave a hopper no force up to a 0.55 bar reduction.
        var rigging = new BrakeRigging(emptyMass, loadedMass);
        var spec = new UicDistributorSpec();
        spec.EmptyRatio = rigging.EmptyRatio(spec.MaximumCylinder);
        foreach (var reduction in new[] { 0.3, 0.45, 0.6, 0.8, 1.0, 1.25 })
        {
            var cylinder = Math.Max(spec.FirstStageCylinder, spec.MaximumCylinder * reduction * Air.Bar / spec.FullServiceReduction);
            var loaded = BrakeRigging.StockBrakingFactor(cylinder);
            var empty = BrakeRigging.StockBrakingFactor(spec.EmptyTarget(cylinder)) * rigging.ForceShare(emptyMass);
            Assert.True(empty > 0, $"no force at a {reduction} bar reduction");
            Assert.InRange(empty / loaded, 0.88, 1.01);
        }
        Assert.Equal(rigging.EmptyCylinder, spec.EmptyTarget(spec.MaximumCylinder), 3);
        // Never more than the loaded setting gives, and never falling as the application deepens.
        for (var bar = 0.05; bar < 3.8; bar += 0.05)
        {
            Assert.True(spec.EmptyTarget(bar * Air.Bar) <= bar * Air.Bar + 1e-6);
            Assert.True(spec.EmptyTarget(bar * Air.Bar) >= spec.EmptyTarget((bar - 0.05) * Air.Bar));
        }
    }

    [Fact]
    public void AFullCarOnLoadedStopsAsTheGameDid() => Assert.Equal(1, Deceleration(Loaded, LoadSetting.Loaded), 6);

    [Fact]
    public void AnEmptyCarOnEmptyStopsAsTheGameDid() => Assert.Equal(1, Deceleration(Empty, LoadSetting.Empty), 6);

    [Fact]
    public void AnEmptyCarLeftOnLoadedBrakesAboutThreeAndAHalfTimesAsHard() =>
        Assert.Equal(Loaded / Empty, Deceleration(Empty, LoadSetting.Loaded), 6);

    [Fact]
    public void AFullCarLeftOnEmptyBrakesWeakly() =>
        Assert.InRange(Deceleration(Loaded, LoadSetting.Empty), 0.25, 0.3);

    [Fact]
    public void APeriodCarBrakesWithItsEmptyForceAtFullPressure()
    {
        // No empty/load equipment: full service at full pressure, and rigging sized to the light weight (ICS pp. 2, 245).
        Assert.Equal(1, Hopper.ForceMultiplier(1, 0, Empty, Hopper.PeriodLeverage), 6);
        Assert.Equal(Empty / Loaded, Hopper.ForceMultiplier(1, 0, Loaded, Hopper.PeriodLeverage), 6);
        // The hand brake stays the game's.
        Assert.Equal(Hopper.ForceMultiplier(0, 1, Loaded), Hopper.ForceMultiplier(0, 1, Loaded, Hopper.PeriodLeverage), 6);
    }

    [Fact]
    public void TheLeverBelongsAtLoadedFromHalfwayUp()
    {
        Assert.Equal(LoadSetting.Empty, Hopper.SettingFor(Empty));
        Assert.Equal(LoadSetting.Empty, Hopper.SettingFor(54999));
        Assert.Equal(LoadSetting.Loaded, Hopper.SettingFor(55000));
        Assert.Equal(LoadSetting.Loaded, Hopper.SettingFor(Loaded));
    }

    [Fact]
    public void TheEmptySettingSitsInAUicEmptyCarsRange()
    {
        // About 1.34 bar for the hopper: real two-stage empty settings run about 1.2 to 1.8 bar.
        var cylinder = 3.8 * Hopper.EmptyRatio(3.8 * Air.Bar);
        Assert.InRange(cylinder, 1.2, 1.8);
    }

    [Fact]
    public void AHandBrakeFollowsTheGamesForceAtHalfAnApplication()
    {
        // Full hand brake, no air, on an empty hopper: half the game's own force, not 3.6 times it.
        Assert.Equal(Holding.HandBrakeShare, Hopper.ForceMultiplier(0, 1, Empty) * 1, 6);
        // Full air on loaded, empty car: the rigging's force, past the hand brake's.
        Assert.Equal(Loaded / Empty, Hopper.ForceMultiplier(1, 1, Empty), 6);
        // Half a hand brake and a light application: whichever gives more.
        var air = 0.1;
        var multiplier = Hopper.ForceMultiplier(air, 0.5, Empty);
        Assert.Equal(Math.Max(air * Loaded / Empty, 0.5 * Holding.HandBrakeShare), multiplier * Math.Max(air, 0.5), 6);
    }
    [Fact]
    public void AnotherModsWeakerHandBrakeIsntHalvedAgain()
    {
        // Railway Brake Shoe at 0.4: the game brakes with a factor of 0.4 from a full hand brake. This mod stands its half
        // aside, so the force is 0.4 of the game's, not 0.2 (tracker item 223).
        var share = Holding.HandBrakeShareBeside(0.4);
        Assert.Equal(1, share, 6);
        Assert.Equal(0.4, Hopper.ForceMultiplier(0, 0.4, Empty, 1, share) * 0.4, 6);
        // Not reducing (off, or its multiplier at 1): this mod's half, as before.
        Assert.Equal(Holding.HandBrakeShare, Holding.HandBrakeShareBeside(1), 6);
        Assert.Equal(Hopper.ForceMultiplier(0.3, 1, Empty), Hopper.ForceMultiplier(0.3, 1, Empty, 1, Holding.HandBrakeShareBeside(1)), 6);
        // With air too: the greater of the cylinder's share of the rigging and the scaled hand brake.
        var air = 0.3;
        Assert.Equal(Math.Max(air * Loaded / Empty, 0.4), Hopper.ForceMultiplier(air, 0.4, Empty, 1, share) * Math.Max(air, 0.4), 6);
    }
}
