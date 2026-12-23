using RealisticBrakes.Core;

namespace RealisticBrakes.Core.Tests;

 public class RussianDistributorTests
{
    private const double Step = 1 / 60.0;
    private const double Charging = 5.0 * Air.Bar;

    // One distributor on a pipe the test sets, as on the bench.
    private sealed class Bench
    {
        public readonly UicDistributor Valve;
        public readonly Chamber Pipe = new(1.0);

        public Bench(UicDistributorSpec spec, BrakingMode mode)
        {
            Valve = new UicDistributor(spec) { Mode = mode };
            Valve.ChargeTo(Air.FromGaugeBar(5));
            Pipe.Pressure = Air.FromGaugeBar(5);
        }

        public double Cylinder => Valve.Cylinder.GaugeBar;

        /// <summary>Takes the pipe to <paramref name="bar"/> at <paramref name="rate"/> bar/s.</summary>
        public void PipeTo(double bar, double rate)
        {
            // The pipe is held to the test's own figure: what the valve draws from it doesn't move it.
            for (var at = Pipe.GaugeBar; at != bar;)
            {
                at += Math.Sign(bar - at) * Math.Min(rate * Step, Math.Abs(bar - at));
                if (Math.Abs(bar - at) < 1e-9)
                    at = bar;
                Pipe.Pressure = Air.FromGaugeBar(at);
                Valve.Step(Pipe, Step);
            }
            Pipe.Pressure = Air.FromGaugeBar(bar);
        }

        public double Until(Func<bool> done, double limit)
        {
            var hold = Pipe.Pressure;
            for (var t = 0.0; t < limit; t += Step)
            {
                if (done())
                    return t;
                Valve.Step(Pipe, Step);
                Pipe.Pressure = hold;
            }
            return double.NaN;
        }

        public void Hold(double seconds) => Until(() => false, seconds);
    }

    private static Bench Freight(BrakingMode mode = BrakingMode.Goods) => new(UicDistributorSpec.Russian483(Charging), mode);
    private static Bench Coach(BrakingMode mode = BrakingMode.Passenger) => new(UicDistributorSpec.Russian292(Charging), mode);

    [Fact]
    public void ASlowLeakAppliesNeitherAndAServiceRateAppliesBoth()
    {
        var freight = Freight();
        freight.PipeTo(4.7, 0.3 / 60);
        Assert.False(freight.Valve.Applied);
        var coach = Coach();
        coach.PipeTo(4.5, 0.5 / 75);
        Assert.False(coach.Valve.Applied);
        foreach (var (bench, least, most) in new[] { (Freight(), 0.3, 0.4), (Coach(), 0.2, 0.3) })
        {
            while (!bench.Valve.Applied && bench.Pipe.GaugeBar > 4)
                bench.PipeTo(bench.Pipe.GaugeBar - 0.005, 0.125);
            Assert.InRange(5 - bench.Pipe.GaugeBar, least, most);
        }
    }

    [Theory]
    [InlineData(true, BrakingMode.Goods, 12, 18)]
    [InlineData(true, BrakingMode.Passenger, 12, 18)]
    [InlineData(false, BrakingMode.Passenger, 5, 7)]
    [InlineData(false, BrakingMode.Goods, 12, 16)]
    public void TheCylinderFillsInItsTime(bool freight, BrakingMode mode, double least, double most)
    {
        var bench = freight ? Freight(mode) : Coach(mode);
        bench.Pipe.Pressure = Air.FromGaugeBar(3.4);
        Assert.InRange(bench.Until(() => bench.Cylinder >= 3.5, 60), least, most);
    }

    [Theory]
    [InlineData(true, BrakingMode.Goods, 15, 25)]
    [InlineData(true, BrakingMode.Passenger, 30, 45)]
    [InlineData(false, BrakingMode.Passenger, 9, 12)]
    [InlineData(false, BrakingMode.Goods, 19, 24)]
    public void TheCylinderEmptiesInItsTime(bool freight, BrakingMode mode, double least, double most)
    {
        var bench = freight ? Freight(mode) : Coach(mode);
        bench.Pipe.Pressure = Air.FromGaugeBar(3.4);
        bench.Hold(90);
        bench.Pipe.Pressure = Air.FromGaugeBar(5);
        Assert.InRange(bench.Until(() => bench.Cylinder <= 0.4, 90), least, most);
    }

    [Fact]
    public void EachLoadStageHoldsItsPressure()
    {
        foreach (var (load, least, most) in new[] { (LoadSetting.Loaded, 3.9, 4.4), (LoadSetting.Medium, 2.7, 3.2), (LoadSetting.Empty, 1.4, 1.8) })
        {
            var bench = Freight();
            bench.Valve.Load = load;
            bench.Pipe.Pressure = Air.FromGaugeBar(3.4);
            bench.Hold(120);
            Assert.InRange(bench.Cylinder, least, most);
        }
        var coach = Coach();
        coach.Pipe.Pressure = Air.FromGaugeBar(3.4);
        coach.Hold(60);
        Assert.InRange(coach.Cylinder, 3.8, 4.2);
    }

    [Fact]
    public void PlainLetsAllGoOnASmallRiseAndMountainReleasesInSteps()
    {
        var plain = Freight();
        var mountain = Freight(BrakingMode.Passenger);
        foreach (var bench in new[] { plain, mountain })
        {
            bench.PipeTo(3.8, 0.25);
            bench.Hold(60);
            var full = bench.Cylinder;
            Assert.True(full > 2.5);
            // Under the rise the plain one holds what it has.
            bench.PipeTo(3.9, 0.05);
            bench.Hold(20);
            if (bench == plain)
                Assert.Equal(full, bench.Cylinder, 2);
            else
                Assert.InRange(bench.Cylinder, 2.5, full - 0.1);
            bench.PipeTo(4.2, 0.05);
            bench.Hold(90);
        }
        Assert.InRange(plain.Cylinder, 0, 0.05);
        Assert.InRange(mountain.Cylinder, 1.5, 2.6);
    }

    [Fact]
    public void AfterAPlainReleaseTheNextApplicationStartsFromThePipe()
    {
        var bench = Freight();
        bench.PipeTo(3.5, 0.25);
        bench.Hold(60);
        bench.PipeTo(4.0, 0.1);
        bench.Hold(5);
        Assert.False(bench.Valve.Applied);
        // At once, half a bar does less: the working chamber is still charging.
        bench.PipeTo(3.5, 0.25);
        bench.Hold(60);
        var early = bench.Cylinder;
        bench.PipeTo(4.0, 0.1);
        bench.Hold(90);
        bench.PipeTo(3.5, 0.25);
        bench.Hold(60);
        // Half a bar from 4.0, not a bar and a half from 5.0.
        Assert.True(bench.Valve.Applied);
        Assert.InRange(bench.Cylinder, 0.8, 1.8);
        Assert.InRange(early, 0, bench.Cylinder - 0.2);
    }

    [Fact]
    public void ALightApplicationHoldsUnderTheRise()
    {
        foreach (var bench in new[] { Freight(), Coach() })
        {
            bench.PipeTo(4.6, 0.25);
            bench.Hold(30);
            var on = bench.Cylinder;
            Assert.True(on * Air.Bar > HeldTrain.Braked);
            bench.PipeTo(4.72, 0.05);
            bench.Hold(60);
            Assert.True(bench.Valve.Applied);
            Assert.Equal(on, bench.Cylinder, 2);
        }
    }

    [Theory]
    [InlineData(8, true)]
    [InlineData(5, false)]
    public void TheAcceleratorOpensOnTheBenchsHole(double hole, bool opens)
    {
        var valve = Coach().Valve;
        var pipe = new Chamber(0.055, Air.FromGaugeBar(5));
        var opened = false;
        for (var t = 0.0; t < 3; t += Step / 5)
        {
            new Orifice(hole).Vent(pipe, Step / 5);
            valve.Step(pipe, Step / 5);
            opened |= valve.Accelerating;
        }
        Assert.Equal(opens, opened);
    }

    [Fact]
    public void AFallAtTheRateOpensTheAcceleratorWithinASecond()
    {
        var bench = Coach();
        bench.PipeTo(4.2, 0.8);
        Assert.True(bench.Valve.Accelerating);
    }

    [Theory]
    [InlineData(1, 0.3)]
    [InlineData(1, 1)]
    [InlineData(1, 5)]
    [InlineData(15, 0.5)]
    [InlineData(15, 2)]
    [InlineData(15, 20)]
    public void ACoachTrainRechargesFromAnEmergencyLetGoAtAnyMoment(int count, double seconds)
    {
        var rig = Coaches(count);
        rig.Valve.Position = DriverValvePosition.Emergency;
        rig.Run(seconds);
        rig.Valve.Position = DriverValvePosition.Running;
        rig.Run(400);
        Assert.All(rig.Cars.Skip(1), c => Assert.False(c.Distributor!.Accelerating));
        Assert.All(rig.Cars, c => Assert.True(c.PipeSection.GaugeBar > 4.7));
    }

    [Fact]
    public void AnEmergencyRunsTheTrainAndAServiceDoesNotSetItOff()
    {
        foreach (var count in new[] { 1, 15 })
        {
            var rig = Coaches(count);
            var opened = 0;
            void Run(double seconds) => rig.RunUntil(() =>
            {
                opened += rig.Cars.Skip(1).Count(c => c.Distributor!.Accelerating);
                return false;
            }, seconds);
            rig.Valve.Position = DriverValvePosition.Apply;
            Run(6);
            rig.Valve.Position = DriverValvePosition.Lap;
            Run(20);
            Assert.Equal(0, opened);
            rig = Coaches(count);
            rig.Valve.Position = DriverValvePosition.Emergency;
            var last = rig.RunUntil(() => rig.Rear.Distributor!.Accelerating, 10);
            Assert.InRange(last, 0, 3);
        }
    }

    [Fact]
    public void AGuestsCoachTakesOverFromTheHostWithoutAnEmergency()
    {
        var guest = Coach();
        // The host's service application, as its mirrors bring it, then the guest's own game.
        for (var bar = 5.0; bar > 4.0; bar -= 0.1)
            guest.Valve.Mirror(Air.FromGaugeBar(5), Air.FromGaugeBar(5), Air.FromGaugeBar(2), Air.FromGaugeBar(bar));
        guest.Pipe.Pressure = Air.FromGaugeBar(4);
        guest.Until(() => { Assert.False(guest.Valve.Accelerating); return false; }, 5);
        Assert.True(guest.Valve.Applied);
        // The host lets go: its working chamber is down at the pipe.
        guest.Valve.Mirror(Air.FromGaugeBar(4.2), Air.FromGaugeBar(4.5), Air.FromGaugeBar(1), Air.FromGaugeBar(4.2));
        Assert.False(guest.Valve.Applied);
        Assert.Equal(0, guest.Valve.DeepestReduction);
    }

    private static Rig Coaches(int count)
    {
        var rig = new Rig(count, engine: LocomotiveBrakeSpec.Russian254(), driver: DriverBrakeValveSpec.Russian394(), valve: () => Coach().Valve);
        rig.Valve.Position = DriverValvePosition.Running;
        rig.Run(5);
        return rig;
    }

    [Fact]
    public void OnlyAnEmergencyOpensTheCoachsAccelerator()
    {
        var service = Coach();
        service.PipeTo(3.4, 0.5);
        Assert.False(service.Valve.Accelerating);
        var emergency = Coach();
        emergency.PipeTo(3.4, 1.2);
        Assert.True(emergency.Valve.Accelerating);
        var freight = Freight();
        freight.PipeTo(3.4, 5);
        Assert.False(freight.Valve.Accelerating);
    }

    [Fact]
    public void TheCoachsReservoirChargesInItsTime()
    {
        var bench = Coach();
        bench.Valve.AuxiliaryReservoir.Pressure = Air.Atmosphere;
        Assert.InRange(bench.Until(() => bench.Valve.AuxiliaryReservoir.GaugeBar >= 4.8, 400), 130, 160);
    }

    // A train of Russian cars behind the No. 394.
    [Theory]
    [InlineData(true, 60)]
    [InlineData(false, 15)]
    public void ATrainAppliesHoldsInLapAndReleases(bool freight, int count)
    {
        var rig = new Rig(count, engine: LocomotiveBrakeSpec.Russian254(), driver: DriverBrakeValveSpec.Russian394(),
            valve: () => freight ? Freight().Valve : Coach().Valve);
        var cars = rig.Cars.Skip(1).ToList();
        rig.Valve.Position = DriverValvePosition.Running;
        rig.Run(30);
        Assert.All(cars, c => Assert.False(c.Distributor!.Applied));
        rig.Valve.Position = DriverValvePosition.Apply;
        rig.RunUntil(() => rig.Valve.EqualizingReservoir.GaugeBar <= 4.0, 30);
        // The pipe's rebound as the valve laps lets no car go.
        rig.Valve.Position = DriverValvePosition.Lap;
        rig.Run(90);
        Assert.All(cars, c => Assert.True(c.Distributor!.Applied && c.CylinderGauge > 1.5 * Air.Bar));
        Assert.All(cars, c => Assert.False(c.Distributor!.Accelerating));
        rig.Valve.Position = DriverValvePosition.Running;
        rig.Run(240);
        Assert.All(cars, c => Assert.True(!c.Distributor!.Applied && c.CylinderGauge < HeldTrain.Braked));
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(true, 60)]
    [InlineData(false, 15)]
    public void SlowServiceAppliesTheTrainToItsEnd(bool freight, int count)
    {
        var rig = new Rig(count, engine: LocomotiveBrakeSpec.Russian254(), driver: DriverBrakeValveSpec.Russian394(),
            valve: () => freight ? Freight().Valve : Coach().Valve);
        rig.Valve.Position = DriverValvePosition.Running;
        rig.Run(30);
        rig.Valve.Position = DriverValvePosition.SlowApply;
        rig.RunUntil(() => rig.Valve.EqualizingReservoir.GaugeBar <= 4.5, 60);
        rig.Valve.Position = DriverValvePosition.Lap;
        rig.Run(60);
        Assert.All(rig.Cars.Skip(1), c => Assert.True(c.Distributor!.Applied && c.CylinderGauge > HeldTrain.Braked));
    }

    [Fact]
    public void AFillingStrokeLeavesNoCarOn()
    {
        var rig = new Rig(60, engine: LocomotiveBrakeSpec.Russian254(), driver: DriverBrakeValveSpec.Russian394(), valve: () => Freight().Valve);
        rig.Valve.Position = DriverValvePosition.Apply;
        rig.RunUntil(() => rig.Valve.EqualizingReservoir.GaugeBar <= 3.8, 30);
        rig.Valve.Position = DriverValvePosition.Lap;
        rig.Run(60);
        rig.Valve.Position = DriverValvePosition.Fill;
        rig.Run(20);
        rig.Valve.Position = DriverValvePosition.Running;
        rig.Run(400);
        Assert.All(rig.Cars.Skip(1), c => Assert.False(c.Distributor!.Applied));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ABledCarOffAirReleases(bool freight)
    {
        var bench = freight ? Freight() : Coach();
        bench.PipeTo(0, 2);
        bench.Hold(60);
        Assert.True(bench.Cylinder > 3);
        bench.Valve.PullRelease();
        bench.Hold(60);
        Assert.False(bench.Valve.Applied);
        Assert.InRange(bench.Cylinder, 0, 0.1);
    }

    [Fact]
    public void TheMiddleStageIsTheMiddleThirdOfTheLoad()
    {
        var rigging = new BrakeRigging(24000, 84000);
        Assert.Equal(LoadSetting.Empty, rigging.SettingOfThree(24000));
        Assert.Equal(LoadSetting.Medium, rigging.SettingOfThree(54000));
        Assert.Equal(LoadSetting.Loaded, rigging.SettingOfThree(84000));
    }
}
