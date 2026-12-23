using RealisticBrakes.Core;

namespace RealisticBrakes.Core.Tests;

/// <summary>Leaks, blown packing, valves that stick, and burst hoses (<see cref="CarFaults"/>, tracker #480).</summary>
public class CarFaultsTests
{
    private const double PerMinute = Air.Bar / 60;

    private static readonly CarFaults Blown = new(0, true, false);
    private static readonly CarFaults Sticking = new(0, false, true);

    private static HeldTrainCar[] Train(Rig rig) =>
        rig.Cars.Select((c, i) => new HeldTrainCar { Name = i == 0 ? "L-001" : $"C-{i:000}", Brake = c, Line = rig.Line }).ToArray();

    // The same ids every run: a seeded generator, not Guid.NewGuid.
    private static List<CarFaults> Fleet(int cars)
    {
        var random = new Random(480);
        var bytes = new byte[16];
        var fleet = new List<CarFaults>();
        for (var i = 0; i < cars; i++)
        {
            random.NextBytes(bytes);
            fleet.Add(CarFaults.Of(new Guid(bytes).ToString()));
        }
        return fleet;
    }

    [Fact]
    public void ACarHasTheSameFaultsEveryTime()
    {
        const string id = "3f0c1b52-7a44-4e0e-9a63-0d8f5b1f2c77";
        Assert.Equal(CarFaults.Of(id).LeakRate, CarFaults.Of(id.ToUpperInvariant().ToLowerInvariant()).LeakRate);
        Assert.NotEqual(CarFaults.Of(id).LeakRate, CarFaults.Of(id.Replace('3', '4')).LeakRate);
        Assert.Equal(default, CarFaults.Of(null));
        Assert.Equal(default, CarFaults.Of(""));
    }

    [Fact]
    public void AFleetLeaksAndFailsAsOftenAsTheDesignSays()
    {
        var fleet = Fleet(50000);
        Assert.InRange(fleet.Average(f => f.LeakRate) / PerMinute, 0.13, 0.145);
        Assert.InRange(fleet.Count(f => f.LeakRate < 0.1 * PerMinute) / 50000.0, 0.69, 0.71);
        Assert.InRange(fleet.Count(f => f.LeakRate > 0.4 * PerMinute) / 50000.0, 0.045, 0.055);
        Assert.InRange(fleet.Count(f => f.Blown) / 50000.0, 0.008, 0.012);
        Assert.InRange(fleet.Count(f => f.Sticks) / 50000.0, 0.008, 0.012);
        // One fault says nothing of the other.
        Assert.InRange(fleet.Count(f => f.Blown && f.Sticks), 0, 15);
    }

    [Fact]
    public void APipeAloneLosesWhatItsLeakSays()
    {
        var car = new CarBrake(15, Rig.Geometry, new UicDistributor());
        car.PipeSection.Pressure = Air.FromGaugeBar(5);
        new CarFaults(0.3 * PerMinute, false, false).Fit(car, on: true, leaks: true);
        for (var i = 0; i < 600; i++)
            car.PipeLeak.OpenToAtmosphere(car.PipeSection, 0.1);
        Assert.InRange(5 - Air.ToGaugeBar(car.PipeSection.Pressure), 0.28, 0.31);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ALeakyTrainStillRunsReleased(bool american)
    {
        // At the US limit throughout, 5 psi a minute.
        var rig = new Rig(40, american: american);
        foreach (var car in rig.Cars)
            new CarFaults(0.34 * PerMinute, false, false).Fit(car, on: true, leaks: true);
        rig.Run(600);
        Assert.Empty(HeldTrain.Find(Train(rig), 0));
        Assert.All(rig.Cars, c => Assert.True(Air.ToGaugeBar(c.PipeSection.Pressure) > 4.7));
        rig.Service(1.5);
        rig.Run(120);
        Assert.All(rig.Cars.Skip(1), c => Assert.True(c.CylinderGauge > Air.Bar));
        rig.Valve.Position = DriverValvePosition.Running;
        rig.Run(300);
        Assert.Empty(HeldTrain.Find(Train(rig), 0));
    }

    [Theory]
    [InlineData(true, 4.8)]
    [InlineData(true, 6.5)]
    [InlineData(false, 4.8)]
    [InlineData(false, 6.5)]
    public void ARussianCarWithItsPackingBlownNeverBrakes(bool freight, double charging)
    {
        var valve = new UicDistributor(freight ? UicDistributorSpec.Russian483(charging * Air.Bar) : UicDistributorSpec.Russian292(charging * Air.Bar));
        var car = new CarBrake(15, Rig.Geometry, valve);
        car.ChargeTo(Air.FromGaugeBar(charging));
        Blown.Fit(car, on: true, leaks: false);
        for (var t = 0.0; t < 60; t += 1 / 300.0)
        {
            car.PipeSection.Pressure = Air.FromGaugeBar(charging - 1.6);
            car.Step(1 / 300.0);
            Assert.True(car.CylinderGauge < HeldTrain.Braked);
        }
    }

    [Fact]
    public void AnAmericanCarWithItsPackingBlownDoesNotBrakeInAnEmergencyEither()
    {
        var rig = new Rig(1, american: true);
        Blown.Fit(rig.Front, on: true, leaks: true);
        rig.Valve.Position = DriverValvePosition.Emergency;
        Assert.True(double.IsNaN(rig.RunUntil(() => rig.Front.CylinderGauge >= HeldTrain.Braked, 60)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AValveThatSticksIsBledOffAnEmptyPipe(bool held)
    {
        var car = new CarBrake(15, Rig.Geometry, new UicDistributor());
        car.ChargeTo(Air.FromGaugeBar(5));
        Sticking.Fit(car, on: true, leaks: false);
        void Run(double seconds)
        {
            for (var t = 0.0; t < seconds; t += 1 / 300.0)
            {
                car.PipeSection.Pressure = Air.Atmosphere;
                car.Step(1 / 300.0);
            }
        }
        Run(60);
        Assert.True(car.CylinderGauge > 3 * Air.Bar);
        car.Valve!.PullRelease();
        car.Valve.ReleaseHeld = held;
        Run(90);
        Assert.True(car.CylinderGauge < HeldTrain.Braked);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACarWithItsPackingBlownDoesNotBrakeAndTheTestNamesIt(bool american)
    {
        var rig = new Rig(10, american: american);
        Blown.Fit(rig.Cars[3], on: true, leaks: true);
        var train = Train(rig);
        var test = new BrakeTest(train);
        void Watch(double seconds)
        {
            var stage = test.At;
            for (var t = 0.0; t < seconds && test.At == stage; t += 0.5)
            {
                rig.Run(0.5);
                test.Watch(train, 0, 0.5);
            }
        }
        Watch(60);
        rig.Service(1.5);
        Watch(400);
        Assert.Equal(BrakeTest.Stage.Failed, test.At);
        Assert.Equal("Brake test failed: 1 of 10 cars didn't brake: C-003 (3 cars away)", test.Text);
        Assert.All(rig.Cars.Skip(1).Where((_, i) => i != 2), c => Assert.True(c.CylinderGauge > Air.Bar));
    }

    [Theory]
    [InlineData(false, 1.5)]
    [InlineData(true, 0.6)]
    public void AValveThatSticksStaysOnUntilItIsBled(bool american, double reduction)
    {
        var rig = new Rig(10, american: american);
        Sticking.Fit(rig.Cars[4], on: true, leaks: true);
        rig.Run(60);
        Assert.Empty(HeldTrain.Find(Train(rig), 0));
        rig.Service(reduction);
        rig.Run(60);
        rig.Valve.Position = DriverValvePosition.Running;
        rig.Run(400);
        var found = Assert.Single(HeldTrain.Find(Train(rig), 0));
        Assert.Equal(HoldCause.Sticking, found.Cause);
        Assert.StartsWith("Brake sticking on: C-004 (4 cars away). Pull the bleed handle", found.Text);
        rig.Cars[4].Valve!.PullRelease();
        rig.Run(120);
        Assert.Empty(HeldTrain.Find(Train(rig), 0));
        // It goes on again with the rest.
        rig.Service(1.5);
        rig.Run(90);
        Assert.True(rig.Cars[4].CylinderGauge > Air.Bar);
    }

    [Fact]
    public void AnAmericanValveThatSticksLetsGoOfAHeavyApplication()
    {
        var rig = new Rig(10, american: true);
        Sticking.Fit(rig.Cars[4], on: true, leaks: true);
        rig.Service(1.5);
        rig.Run(90);
        rig.Valve.Position = DriverValvePosition.Running;
        rig.Run(400);
        Assert.Empty(HeldTrain.Find(Train(rig), 0));
    }

    [Fact]
    public void TurnedOffTheFaultsAreGone()
    {
        var car = new CarBrake(15, Rig.Geometry, new AarControlValve());
        var faults = new CarFaults(PerMinute, true, true);
        faults.Fit(car, on: true, leaks: false);
        Assert.True(!car.PipeLeak.IsOpen && car.CylinderLeak.IsOpen && car.ControlValve!.Sticks);
        faults.Fit(car, on: false, leaks: true);
        Assert.True(!car.PipeLeak.IsOpen && !car.CylinderLeak.IsOpen && !car.ControlValve!.Sticks);
    }

    [Fact]
    public void AThirtyCarTrainBurstsAHoseAboutOnceInAHundredKilometers()
    {
        Assert.InRange(1 / HoseBurst.Chance(30, 1), 99_000, 101_000);
        Assert.Equal(0, HoseBurst.Chance(0, 100));
        Assert.Equal(0, HoseBurst.Chance(30, 0));
    }
}
