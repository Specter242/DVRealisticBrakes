using RealisticBrakes.Core;

namespace RealisticBrakes.Core.Tests;

/// <summary>One car's distributor against a pipe held at a set pressure.</summary>
public class UicDistributorTests
{
    private const double Dt = 0.002;

    private static (UicDistributor valve, Chamber pipe) Charged(BrakingMode mode = BrakingMode.Goods)
    {
        var valve = new UicDistributor { Mode = mode };
        var pipe = new Chamber(1000, Air.FromGaugeBar(5));
        valve.ChargeTo(pipe.Pressure);
        return (valve, pipe);
    }

    /// <summary>Holds the pipe at <paramref name="bar"/> gauge and runs until <paramref name="done"/>; returns the time, or NaN.</summary>
    private static double Hold(UicDistributor valve, Chamber pipe, double bar, Func<bool> done, double limit = 300)
    {
        for (var t = 0.0; t < limit; t += Dt)
        {
            pipe.Pressure = Air.FromGaugeBar(bar);
            valve.Step(pipe, Dt);
            if (done())
                return t + Dt;
        }
        return double.NaN;
    }

    [Theory]
    [InlineData(BrakingMode.Goods, 18, 30, 45, 60)]
    [InlineData(BrakingMode.Passenger, 3, 5, 15, 20)]
    public void FillsAndReleasesInUic543sTimes(BrakingMode mode, double applyMin, double applyMax, double releaseMin, double releaseMax)
    {
        var (valve, pipe) = Charged(mode);
        // Application time: to 95 % of the full 3.8 bar (UIC 543).
        var apply = Hold(valve, pipe, 3.0, () => valve.Cylinder.GaugeBar >= 0.95 * 3.8);
        Assert.InRange(apply, applyMin, applyMax);
        Hold(valve, pipe, 3.0, () => false, 30);
        Assert.Equal(3.8, valve.Cylinder.GaugeBar, 2);
        // Release time: down to 0.4 bar.
        var release = Hold(valve, pipe, 5.0, () => valve.Cylinder.GaugeBar <= 0.4);
        Assert.InRange(release, releaseMin, releaseMax);
    }

    [Fact]
    public void AppliesWithin1Point2SecondsOfA0Point6BarDropOver6Seconds()
    {
        var (valve, pipe) = Charged();
        var t = 0.0;
        while (!valve.Applied && t < 6)
        {
            pipe.Pressure = Air.FromGaugeBar(5 - 0.1 * t);
            valve.Step(pipe, Dt);
            t += Dt;
        }
        Assert.InRange(t, 0, 1.2);
    }

    [Fact]
    public void IgnoresASlowLeakOf0Point3BarAMinute()
    {
        var (valve, pipe) = Charged();
        for (var t = 0.0; t < 180; t += Dt)
        {
            pipe.Pressure = Air.FromGaugeBar(5 - 0.3 * t / 60);
            valve.Step(pipe, Dt);
            Assert.False(valve.Applied, $"applied at {t:F1} s on a slow leak");
        }
    }

    [Fact]
    public void TheCheckValveKeepsTheReservoirOutOfThePipe()
    {
        var (valve, pipe) = Charged();
        var pipeMass = 0.0;
        for (var t = 0.0; t < 60; t += Dt)
        {
            pipe.Pressure = Air.FromGaugeBar(3.5);
            pipeMass = pipe.Mass;
            valve.Step(pipe, Dt);
            Assert.True(pipe.Mass <= pipeMass + 1e-12, "the reservoir fed the pipe");
        }
        // The reservoir gave only what the cylinder took.
        Assert.InRange(valve.AuxiliaryReservoir.GaugeBar, 4.3, 4.7);
    }

    [Fact]
    public void ReleasesInSteps()
    {
        var (valve, pipe) = Charged(BrakingMode.Passenger);
        Hold(valve, pipe, 3.5, () => false, 30);
        Assert.Equal(3.8, valve.Cylinder.GaugeBar, 1);
        // Back up halfway: the cylinder comes down halfway and holds there.
        Hold(valve, pipe, 4.25, () => false, 30);
        Assert.True(valve.Applied);
        Assert.Equal(1.9, valve.Cylinder.GaugeBar, 1);
        Hold(valve, pipe, 5.0, () => false, 30);
        Assert.False(valve.Applied);
        Assert.Equal(0, valve.Cylinder.GaugeBar, 2);
    }

    [Fact]
    public void AMinimumReductionGivesTheFirstStage()
    {
        var (valve, pipe) = Charged(BrakingMode.Passenger);
        Hold(valve, pipe, 4.8, () => false, 20);
        Assert.True(valve.Applied);
        Assert.Equal(0.6, valve.Cylinder.GaugeBar, 1);
    }

    [Fact]
    public void RepeatedApplicationsDontUseTheBrakeUp()
    {
        var (valve, pipe) = Charged(BrakingMode.Passenger);
        for (var cycle = 0; cycle < 5; cycle++)
        {
            Hold(valve, pipe, 4.0, () => false, 20);
            Hold(valve, pipe, 4.6, () => false, 20);
        }
        // The pipe stood above the reservoir between applications and topped it up through the check valve.
        Hold(valve, pipe, 3.5, () => false, 30);
        Assert.Equal(3.8, valve.Cylinder.GaugeBar, 1);
    }

    [Fact]
    public void TheOverloadLimiterKeepsAHeldStrokeOutOfTheControlReservoir()
    {
        var (valve, pipe) = Charged();
        // A long filling stroke: the control reservoir stops at the low-pressure overcharge (EP0797521's overload limiter).
        Hold(valve, pipe, 6.0, () => false, 120);
        Assert.InRange(valve.ControlReservoir.GaugeBar, 5.39, 5.4);
        // So the pipe brought back down to it at once leaves the brake off.
        Hold(valve, pipe, 5.4, () => false, 10);
        Assert.False(valve.Applied, "a held stroke's pressure let down to the low overcharge applied the brake");
    }

    [Fact]
    public void TheLowOverchargeReachesTheControlReservoirAndADropAtOnceApplies()
    {
        // cj187 (2026-10-31): a train charged to 5.5 bar and given a fresh engine's 5.0 went there "instantly ... with no
        // effect on the cylinders". On real distributors the low-pressure overcharge reaches the control reservoir, and a
        // drop at once applies the brake; the brake valve lets it down slowly so that it doesn't.
        var (valve, pipe) = Charged();
        Hold(valve, pipe, 5.4, () => false, 120);
        Assert.InRange(valve.ControlReservoir.GaugeBar, 5.39, 5.4);
        Hold(valve, pipe, 5.0, () => false, 30);
        Assert.True(valve.Applied, "the overcharge dropped at once left the brake off");
        Assert.InRange(valve.Cylinder.GaugeBar, 3.8 * 0.4 / 1.5 - 0.15, 3.8 * 0.4 / 1.5 + 0.15);
    }

    [Fact]
    public void ABrakeMadeDuringAnOverchargeReleasesFully()
    {
        var (valve, pipe) = Charged();
        Hold(valve, pipe, 5.4, () => false, 120);
        // The brake valve carries its overcharge through the application: half a bar under it asks for half a bar's share,
        // and the release goes back to it.
        Hold(valve, pipe, 4.9, () => false, 60);
        Assert.Equal(3.8 * 0.5 / 1.5, valve.Cylinder.GaugeBar, 1);
        Hold(valve, pipe, 5.4, () => false, 120);
        Assert.False(valve.Applied, "the car stayed applied after the release");
        Assert.InRange(valve.Cylinder.GaugeBar, 0, 0.05);
    }

    [Fact]
    public void AnOverchargeLetDownSlowlyDoesNot()
    {
        var (valve, pipe) = Charged();
        Hold(valve, pipe, 5.4, () => false, 120);
        for (var t = 0.0; t < 240; t += Dt)
        {
            pipe.Pressure = Air.FromGaugeBar(5.4 - 0.4 * t / 240);
            valve.Step(pipe, Dt);
            Assert.False(valve.Applied, $"applied at {t:F1} s while the overcharge was let down");
        }
    }

    [Fact]
    public void TheReleaseValveFreesACarStandingOffAir()
    {
        var (valve, pipe) = Charged();
        Hold(valve, pipe, 0, () => false, 60);
        Assert.True(valve.Cylinder.GaugeBar > 3.5);
        var aux = valve.AuxiliaryReservoir.GaugeBar;
        valve.PullRelease();
        Hold(valve, pipe, 0, () => false, 120);
        Assert.False(valve.Applied);
        Assert.Equal(0, valve.Cylinder.GaugeBar, 2);
        Assert.Equal(aux, valve.AuxiliaryReservoir.GaugeBar, 6);
    }

    [Fact]
    public void AShortPullLetsGoWithinSecondsAndClosesByItself()
    {
        var (valve, pipe) = Charged();
        Hold(valve, pipe, 0, () => false, 60);
        valve.PullRelease();
        var t = 0.0;
        while (valve.Applied && t < 30)
        {
            Hold(valve, pipe, 0, () => false, 0.1);
            t += 0.1;
        }
        Assert.InRange(t, 0.5, 10);
        // Closed by itself: the control reservoir rests at the pipe, not drained to nothing over the next minute.
        var control = valve.ControlReservoir.Pressure;
        Hold(valve, pipe, 0, () => false, 60);
        Assert.False(valve.Applied);
        Assert.InRange(valve.ControlReservoir.Pressure, Air.Atmosphere - 1, control + 1);
    }

    [Fact]
    public void AHeldPullDrainsTheAuxiliaryReservoir()
    {
        var (valve, pipe) = Charged();
        Hold(valve, pipe, 0, () => false, 60);
        valve.ReleaseHeld = true;
        Hold(valve, pipe, 0, () => false, 120);
        valve.ReleaseHeld = false;
        Assert.False(valve.Applied);
        Assert.True(valve.AuxiliaryReservoir.GaugeBar < 0.05);
        Assert.True(valve.ControlReservoir.GaugeBar < 0.05);
    }

    [Fact]
    public void ACarReleasedByHandAppliesAgainOnAFurtherReduction()
    {
        var (valve, pipe) = Charged();
        Hold(valve, pipe, 4.0, () => false, 40);
        Assert.True(valve.Applied);
        valve.PullRelease();
        Hold(valve, pipe, 4.0, () => false, 90);
        Assert.False(valve.Applied);
        Assert.Equal(0, valve.Cylinder.GaugeBar, 2);
        Hold(valve, pipe, 3.3, () => false, 40);
        Assert.True(valve.Applied);
    }

    [Fact]
    public void TheEmptySettingBrakesLess()
    {
        var (valve, pipe) = Charged(BrakingMode.Passenger);
        valve.Load = LoadSetting.Empty;
        Hold(valve, pipe, 3.0, () => false, 30);
        Assert.InRange(valve.Cylinder.GaugeBar, 1.5, 1.7);
    }

    [Fact]
    public void AnIsolatedCarTakesNoAirFromThePipeAndStaysReleasedOncePulled()
    {
        var (valve, pipe) = Charged();
        valve.Isolated = true;
        valve.PullRelease();
        Hold(valve, pipe, 0, () => false, 30);
        Assert.Equal(0, valve.Cylinder.GaugeBar, 3);
        Assert.Equal(0, valve.PipeDraw);
    }

    [Fact]
    public void RestoreSetsReleasedAndAppliedStatesFromPressures()
    {
        var released = new UicDistributor();
        released.Restore(Air.FromGaugeBar(5.0), Air.FromGaugeBar(4.8), 0, Air.FromGaugeBar(4.95));
        Assert.False(released.Applied);
        Assert.Equal(0, released.DeepestReduction);
        Assert.Equal(Air.Atmosphere, released.Cylinder.Pressure, 6);
        Assert.Equal(Air.Atmosphere, released.QuickServiceChamber.Pressure, 6);
        Assert.Equal(5.0, released.ControlReservoir.GaugeBar, 6);
        Assert.Equal(4.8, released.AuxiliaryReservoir.GaugeBar, 6);

        var applied = new UicDistributor();
        applied.Restore(Air.FromGaugeBar(5.0), Air.FromGaugeBar(4.7), Air.FromGaugeBar(1.9), Air.FromGaugeBar(4.25));
        Assert.True(applied.Applied);
        Assert.Equal(0.75 * Air.Bar, applied.DeepestReduction, 3);
        Assert.Equal(1.9, applied.Cylinder.GaugeBar, 6);
    }

    [Fact]
    public void RestoreLatchPreservesGraduatedReleaseAndClearsWhenReleased()
    {
        var valve = new UicDistributor { Mode = BrakingMode.Passenger };
        var pipe = new Chamber(1000, Air.FromGaugeBar(4.92));
        // Pipe is within ApplyThreshold (0.1 bar) of CR, but still past ReleaseThreshold (0.05 bar): mid-graduated release.
        valve.Restore(Air.FromGaugeBar(5.0), Air.FromGaugeBar(5.0), Air.FromGaugeBar(0.25), pipe.Pressure);
        Assert.False(valve.Applied);
        valve.RestoreLatch(applied: true, deepest: 1.0 * Air.Bar);
        Assert.True(valve.Applied);
        Assert.Equal(1.0 * Air.Bar, valve.DeepestReduction, 6);

        Hold(valve, pipe, 4.92, () => false, 20);
        // Because deepestReduction > reduction + ReleasingMargin, the first-stage 0.6 bar floor does not re-engage.
        Assert.True(valve.Applied);
        Assert.InRange(valve.Cylinder.GaugeBar, 0.15, 0.30);

        valve.RestoreLatch(applied: false, deepest: 1.0 * Air.Bar);
        Assert.False(valve.Applied);
        Assert.Equal(0, valve.DeepestReduction);
    }

    [Fact]
    public void RestoreReleaseValveResumesVentingControlReservoirUntilReleased()
    {
        var valve = new UicDistributor { Mode = BrakingMode.Passenger };
        var pipe = new Chamber(1000, Air.Atmosphere);
        valve.Restore(Air.FromGaugeBar(5.0), Air.FromGaugeBar(4.5), Air.FromGaugeBar(3.8), pipe.Pressure);
        Assert.True(valve.Applied);
        valve.RestoreReleaseValve(true);
        Assert.True(valve.ReleaseValveOpen);

        Hold(valve, pipe, 0, () => false, 60);
        Assert.False(valve.Applied);
        Assert.False(valve.ReleaseValveOpen);
        Assert.Equal(0, valve.Cylinder.GaugeBar, 2);
        Assert.Equal(4.5, valve.AuxiliaryReservoir.GaugeBar, 4);
    }

    [Fact]
    public void CuttingOutAChargedCarDumpsItsReservoirAndAppliesItFromTheControlChamber()
    {
        var (valve, pipe) = Charged();
        valve.Isolated = true;
        Hold(valve, pipe, 5, () => false, 30);
        Assert.True(Air.ToGaugeBar(valve.Cylinder.Pressure) > 1.5, $"cylinder {Air.ToGaugeBar(valve.Cylinder.Pressure):F2} bar");
        // Regression readings from the boxcar check, not UIC release times. The dump starts at cut-out.
        Assert.InRange(valve.AuxiliaryReservoir.GaugeBar, 1.0, 1.1);
        var dump = 30 + Hold(valve, pipe, 5, () => valve.AuxiliaryReservoir.GaugeBar < 0.3, 30);
        Assert.InRange(dump, 42, 44);
        Hold(valve, pipe, 5, () => false, 90 - dump);
        Assert.InRange(Air.ToGaugeBar(valve.AuxiliaryReservoir.Pressure), -0.01, 0.05);
        Assert.True(valve.IsolatedHolding);
        Hold(valve, pipe, 5, () => false, 300);
        Assert.True(Air.ToGaugeBar(valve.Cylinder.Pressure) > 1.5, "it holds until the release is pulled");
    }

    [Theory]
    [InlineData(30)]
    [InlineData(90)]
    public void PullingTheReleaseOnACutOutCarVentsItAndItStaysReleased(double pullAfter)
    {
        var (valve, pipe) = Charged();
        valve.Isolated = true;
        Hold(valve, pipe, 5, () => false, pullAfter);
        Assert.InRange(valve.Cylinder.GaugeBar, 2.4, 2.45);
        valve.PullRelease();
        Hold(valve, pipe, 5, () => false, 30);
        Assert.InRange(valve.AuxiliaryReservoir.GaugeBar, 0, 0.05);
        Assert.InRange(valve.Cylinder.GaugeBar, 0.3, 0.4);
        var vent = 30 + Hold(valve, pipe, 5, () => valve.Cylinder.GaugeBar < 0.05 && valve.ControlReservoir.GaugeBar < 0.1, 30);
        Assert.InRange(vent, 41, 43);
        Assert.False(valve.IsolatedHolding);
        Assert.True(valve.ReleaseValveOpen, "the pull is kept while cut out, so a save keeps it");
        Hold(valve, pipe, 5, () => false, 120);
        Assert.InRange(Air.ToGaugeBar(valve.Cylinder.Pressure), -0.01, 0.05);
        Assert.InRange(Air.ToGaugeBar(valve.ControlReservoir.Pressure), -0.01, 0.05);
    }

    [Fact]
    public void ACutOutCarCutBackInChargesAndWorksAsBefore()
    {
        var (valve, pipe) = Charged();
        valve.Isolated = true;
        Hold(valve, pipe, 5, () => false, 30);
        valve.PullRelease();
        Hold(valve, pipe, 5, () => false, 60);
        valve.Isolated = false;
        Assert.False(valve.ReleaseValveOpen);
        Hold(valve, pipe, 5, () => false, 600);
        Assert.InRange(Air.ToGaugeBar(valve.AuxiliaryReservoir.Pressure), 4.8, 5.05);
        Assert.InRange(Air.ToGaugeBar(valve.Cylinder.Pressure), 0, 0.05);
        Hold(valve, pipe, 3.5, () => false, 60);
        Assert.True(Air.ToGaugeBar(valve.Cylinder.Pressure) > 3, "it brakes again once cut in");
    }
}
