using RealisticBrakes.Core;

namespace RealisticBrakes.Core.Tests;

/// <summary>"Why won't it move?" (<see cref="HeldTrain"/>, tracker #478).</summary>
public class HeldTrainTests
{
    private static HeldTrainCar[] Train(IReadOnlyList<CarBrake> cars, BrakeLine line) =>
        cars.Select((c, i) => new HeldTrainCar { Name = i == 0 ? "L-001" : $"C-{i:000}", Brake = c, Line = line }).ToArray();

    private static HeldTrainCar[] Train(Rig rig) => Train(rig.Cars, rig.Line);

    private static HoldCause[] Causes(HeldTrainCar[] train, int player = 0) => HeldTrain.Find(train, player).Select(f => f.Cause).ToArray();

    [Fact]
    public void AReleasedTrainIsHeldByNothing()
    {
        Assert.Empty(HeldTrain.Find(Train(new Rig(10)), 0));
        Assert.Empty(HeldTrain.Find(Train(new Rig(10, american: true)), 0));
        var vacuum = new VacuumRig(10, 10);
        vacuum.Run(30);
        Assert.Empty(HeldTrain.Find(Train(vacuum.Cars, vacuum.Line), 0));
        Assert.Equal("The brakes are off on all 11 cars", HeldTrain.Free(11));
    }

    [Fact]
    public void AnAppliedTrainBrakeIsNamedOnceByItsEngine()
    {
        var rig = new Rig(10);
        rig.Service(1.0);
        rig.Run(40);
        var found = Assert.Single(HeldTrain.Find(Train(rig), 0));
        Assert.Equal(HoldCause.TrainBrake, found.Cause);
        Assert.Equal("Train brake on, from L-001: put it in release or running", found.Text);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AReleaseUnderWayIsSaidToTakeTimeAndThenEnds(bool american)
    {
        var rig = new Rig(20, american: american);
        rig.Service(1.5);
        rig.Run(60);
        rig.Valve.Position = DriverValvePosition.Running;
        rig.Run(3);
        Assert.Contains(HoldCause.Releasing, Causes(Train(rig)));
        rig.Run(300);
        Assert.Empty(Causes(Train(rig)));
    }

    [Fact]
    public void HandBrakesAreListedNearestFirstAndTheRestCounted()
    {
        var train = Train(new Rig(10));
        foreach (var i in new[] { 2, 5, 7, 8, 10 })
            train[i].HandBrake = 1;
        var found = Assert.Single(HeldTrain.Find(train, 6));
        Assert.Equal(new[] { 5, 7, 8, 2, 10 }, found.Cars);
        Assert.Equal("Hand brakes on: C-005 (next car), C-007, C-008 and 2 more", found.Text);
    }

    [Fact]
    public void CarsBrakedBehindAShutCockBlameTheCock()
    {
        // Braked, then the cock shut after the fourth car, and the front released: two lines of one train.
        var rig = new Rig(10);
        rig.Service(1.5);
        rig.Run(60);
        var front = new BrakeLine(rig.Cars.Take(5).ToList(), Rig.Geometry);
        var rear = new BrakeLine(rig.Cars.Skip(5).ToList(), Rig.Geometry);
        rig.Valve.Position = DriverValvePosition.Running;
        for (var i = 0; i < 60 * 180; i++)
        {
            rig.Engine.CompressorFlow = rig.Engine.MainReservoir.Pressure < Air.FromAbsoluteBar(9) ? Rig.FreeAir(100) : 0;
            front.Advance(Rig.Frame);
            rear.Advance(Rig.Frame);
        }
        var train = Train(rig.Cars, front);
        for (var i = 5; i < train.Length; i++)
            train[i].Line = rear;
        train[4].ToNext = PipeBreak.CockShut;
        var found = Assert.Single(HeldTrain.Find(train, 0));
        Assert.Equal(HoldCause.BrokenPipe, found.Cause);
        Assert.Equal("Brake pipe cock shut between C-004 and C-005 (4 cars away): the cars beyond can't release", found.Text);
        // The same train seen from its other end names the same cock.
        Array.Reverse(train);
        for (var i = 0; i + 1 < train.Length; i++)
            train[i].ToNext = i == 5 ? PipeBreak.HoseOff : PipeBreak.None;
        found = Assert.Single(HeldTrain.Find(train, 10));
        Assert.Equal(HoldCause.BrokenPipe, found.Cause);
        Assert.StartsWith("Brake hose off between C-005 and C-004", found.Text);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CarsOnAPipeOpenToTheAirAreNotSaidToNeedOnlyTime(bool american)
    {
        // In game with a hose off (job 7909): "Brakes still coming off: L-057, CPS544, CBX209 and 1 more. Give them time".
        var rig = new Rig(10, american: american);
        rig.Service(1.5);
        rig.Run(60);
        rig.Valve.Position = DriverValvePosition.Running;
        rig.Run(3);
        var train = Train(rig);
        Assert.Contains(HoldCause.Releasing, Causes(train));
        train[10].OpenCock = true;
        var causes = Causes(train);
        Assert.Contains(HoldCause.OpenCock, causes);
        Assert.DoesNotContain(HoldCause.Releasing, causes);
        // An opening in another pipe has nothing to do with these cars.
        train[10].Line = new BrakeLine(new Rig(1).Cars.ToList(), Rig.Geometry);
        Assert.Contains(HoldCause.Releasing, Causes(train));
    }

    [Fact]
    public void ACutOutBrakeValveLeavesNoneToReleaseTheTrain()
    {
        var rig = new Rig(5);
        rig.Service(1.5);
        rig.Run(60);
        rig.Valve.CutIn = false;
        var causes = Causes(Train(rig));
        Assert.Contains(HoldCause.NoBrakeValve, causes);
        Assert.DoesNotContain(HoldCause.TrainBrake, causes);
    }

    [Fact]
    public void AnOverchargedCarIsToldToBleed()
    {
        // Charged to 5.5 bar behind another engine: at 5.0 bar in running it stays on.
        var rig = new Rig(5);
        rig.Cars[3].Distributor!.ControlReservoirCeiling = double.NaN;
        rig.Cars[3].Distributor!.ControlReservoir.Pressure = Air.FromGaugeBar(5.5);
        rig.Run(30);
        var found = Assert.Single(HeldTrain.Find(Train(rig), 0));
        Assert.Equal(HoldCause.Overcharged, found.Cause);
        Assert.Contains("C-003 (3 cars away). Pull the bleed handle", found.Text);
    }

    [Fact]
    public void ARetainerIsNamedOnceTheReleaseIsOver()
    {
        var rig = new Rig(5, american: true);
        rig.Cars[2].ControlValve!.Retainer = Retainer.HighPressure;
        rig.Service(1.5);
        rig.Run(60);
        rig.Valve.Position = DriverValvePosition.Running;
        rig.Run(200);
        var found = Assert.Single(HeldTrain.Find(Train(rig), 0));
        Assert.Equal(HoldCause.Retainer, found.Cause);
        Assert.Contains("C-002", found.Text);
    }

    [Fact]
    public void TheEnginesOwnTroublesAreNamed()
    {
        var rig = new Rig(5);
        rig.Engine.Independent = 1;
        rig.Run(20);
        Assert.Equal(new[] { HoldCause.Independent }, Causes(Train(rig)));
        rig.Engine.Independent = 0;
        rig.Run(20);
        rig.Engine.MainReservoir.Pressure = Air.FromGaugeBar(3);
        rig.Front.PipeSection.Pressure = rig.Cars[0].PipeSection.Pressure = Air.FromGaugeBar(3);
        Assert.Contains(HoldCause.MainReservoir, Causes(Train(rig)));
        var train = Train(new Rig(5));
        train[0].PowerCut = true;
        train[5].OpenCock = true;
        train[4].CabooseValve = 1;
        Assert.Equal(new[] { HoldCause.PowerCut, HoldCause.OpenCock, HoldCause.CabooseValve }, Causes(train));
    }

    [Fact]
    public void EveryBreakOnTheWayToABrakedCarIsBlamed()
    {
        // A review, 2026-12-21: engine, shut cock, released cars, hose off, braked cars: with no valve on either side of the
        // second gap, neither was named, and the driver was told no brake valve was cut in.
        var rig = new Rig(9);
        var front = new BrakeLine(rig.Cars.Take(4).ToList(), Rig.Geometry);
        var middle = new BrakeLine(rig.Cars.Skip(4).Take(3).ToList(), Rig.Geometry);
        var rear = new BrakeLine(rig.Cars.Skip(7).ToList(), Rig.Geometry);
        rig.Rear.PipeLeak = new Orifice(25);
        for (var i = 0; i < 60 * 60; i++)
            rear.Advance(Rig.Frame);
        var train = Train(rig.Cars, front);
        for (var i = 4; i < train.Length; i++)
            train[i].Line = i < 7 ? middle : rear;
        train[3].ToNext = PipeBreak.CockShut;
        train[6].ToNext = PipeBreak.HoseOff;
        var found = Assert.Single(HeldTrain.Find(train, 0));
        Assert.Equal(HoldCause.BrokenPipe, found.Cause);
        Assert.Equal(new[] { 3, 6 }, found.Cars);
        Assert.Equal("Brake pipe cock shut between C-003 and C-004 (3 cars away), and 1 more like it: the cars beyond can't release", found.Text);
    }

    [Fact]
    public void ASoundReleaseIsNeverCalledAnOvercharge()
    {
        // A review, 2026-12-21: near the end of a G release the pipe is up but a car still presses.
        foreach (var stroke in new[] { false, true })
        {
            var rig = new Rig(15);
            if (stroke)
            {
                rig.Valve.Position = DriverValvePosition.Fill;
                rig.Run(20);
                rig.Valve.Position = DriverValvePosition.Running;
                rig.Run(5);
            }
            rig.Service(1.5);
            rig.Run(60);
            rig.Valve.Position = DriverValvePosition.Running;
            for (var t = 0; t < 240; t++)
            {
                rig.Run(1);
                Assert.DoesNotContain(HoldCause.Overcharged, Causes(Train(rig)));
            }
        }
    }

    [Theory]
    [InlineData(DriverValvePosition.Running, 0.5, "put the independent in running")]
    [InlineData(DriverValvePosition.Holding, 0.25, "put the train brake in running")]
    [InlineData(DriverValvePosition.Holding, 0.5, "put the train brake and the independent in running")]
    public void AnEtEngineIsToldWhichHandlesHoldIt(DriverValvePosition train, double independent, string remedy)
    {
        var rig = new Rig(5, american: true, engine: LocomotiveBrakeSpec.EtSteam(), driver: DriverBrakeValveSpec.H6());
        rig.Engine.Independent = 0.25;
        rig.Run(5);
        rig.Valve.Position = DriverValvePosition.Apply;
        rig.Run(6);
        rig.Valve.Position = DriverValvePosition.Lap;
        rig.Run(20);
        rig.Engine.Independent = independent; // 0.25 running, 0.5 lap
        rig.Valve.Position = DriverValvePosition.Fill;
        rig.Run(10);
        rig.Valve.Position = train;
        rig.Run(60);
        var found = HeldTrain.Find(Train(rig), 0).Single(f => f.Cause == HoldCause.EngineHolding);
        Assert.EndsWith(remedy, found.Text);
    }

    [Fact]
    public void WhatTheAdapterReadsIsTold()
    {
        var train = Train(new Rig(5));
        train[2].Parted = true;
        var found = Assert.Single(HeldTrain.Find(train, 0));
        Assert.Equal("Parted from its engine with the brake still on: C-002 (2 cars away). Pull the bleed handle", found.Text);
        train[2].Parted = false;
        // A leak the brake valve keeps up with holds nothing.
        train[5].LeakingCock = true;
        Assert.Empty(HeldTrain.Find(train, 0));
        train[5].Brake.PipeSection.Pressure = Air.FromGaugeBar(4);
        Assert.Contains(HoldCause.LeakingCock, Causes(train));
    }

    [Fact]
    public void AnotherModsIndependentOnACarIsNamed()
    {
        var rig = new Rig(5);
        rig.Cars[5].Valve!.IndependentCylinder = 2.8 * Air.Bar;
        rig.Run(20);
        var found = Assert.Single(HeldTrain.Find(Train(rig), 0));
        Assert.Equal("Independent brake on: C-005 (5 cars away). Release it", found.Text);
    }

    [Fact]
    public void ACutOutCarStillBrakedIsNamed()
    {
        var rig = new Rig(5);
        rig.Service(1.5);
        rig.Run(60);
        rig.Cars[2].Distributor!.Isolated = true;
        rig.Valve.Position = DriverValvePosition.Running;
        rig.Run(200);
        var found = Assert.Single(HeldTrain.Find(Train(rig), 0));
        Assert.Equal(HoldCause.CutOut, found.Cause);
    }

    [Fact]
    public void AVacuumTrainIsReadInItsOwnTerms()
    {
        var rig = new VacuumRig(5, 10);
        rig.Engine.Position = VacuumValvePosition.Emergency;
        rig.Run(20);
        Assert.Equal(new[] { HoldCause.TrainBrake }, Causes(Train(rig.Cars, rig.Line)));
        rig.Engine.Position = VacuumValvePosition.Running;
        rig.Engine.PumpOn = false;
        rig.Run(5);
        Assert.Contains(HoldCause.NoVacuum, Causes(Train(rig.Cars, rig.Line)));
        rig.Engine.PumpOn = true;
        rig.Engine.Position = VacuumValvePosition.Release;
        rig.Run(5);
        Assert.Contains(HoldCause.Releasing, Causes(Train(rig.Cars, rig.Line)));
        rig.Run(300);
        Assert.Empty(Causes(Train(rig.Cars, rig.Line)));
    }

    [Theory]
    [InlineData(DriverValvePosition.LapWithoutFeed, 5.0, 3.5, true)]
    [InlineData(DriverValvePosition.Lap, 5.0, 3.5, false)]
    [InlineData(DriverValvePosition.Lap, 4.88, 4.88, true)]
    public void AValveLappedOnABrakedTrainHoldsIt(DriverValvePosition lap, double equalizing, double pipe, bool holds)
    {
        var rig = new Rig(5);
        rig.Valve.Position = lap;
        rig.Valve.EqualizingReservoir.Pressure = Air.FromGaugeBar(equalizing);
        foreach (var car in rig.Cars)
            car.PipeSection.Pressure = Air.FromGaugeBar(pipe);
        Assert.Equal(holds, Causes(Train(rig)).Contains(HoldCause.TrainBrake));
    }

    [Fact]
    public void AVacuumCarStillEmptyingIsNotCalledOvercharged()
    {
        var rig = new VacuumRig(5, 10);
        rig.Engine.Position = VacuumValvePosition.Emergency;
        rig.Run(20);
        rig.Engine.Position = VacuumValvePosition.Release;
        for (var i = 0; i < 300; i++)
        {
            rig.Run(1);
            Assert.DoesNotContain(HoldCause.Overcharged, Causes(Train(rig.Cars, rig.Line)));
        }
    }

    [Fact]
    public void AnAmericanCarCutOutOrBledIsOnItsWayOff()
    {
        var rig = new Rig(5, american: true);
        rig.Service(1.5);
        rig.Run(60);
        rig.Cars[2].ControlValve!.Isolated = true;
        rig.Run(1);
        var found = HeldTrain.Find(Train(rig), 0);
        Assert.DoesNotContain(found, f => f.Cause == HoldCause.CutOut);
        Assert.Contains(found, f => f.Cause == HoldCause.Releasing && f.Cars.SequenceEqual(new[] { 2 }));
    }

    [Fact]
    public void ABreakIsAsFarAsTheNearerOfItsTwoCars()
    {
        var rig = new Rig(3);
        rig.Service(1.5);
        rig.Run(60);
        var train = Train(rig.Cars, new BrakeLine(rig.Cars.Take(2).ToList(), Rig.Geometry));
        train[2].Line = train[3].Line = new BrakeLine(rig.Cars.Skip(2).ToList(), Rig.Geometry);
        train[1].ToNext = PipeBreak.CockShut;
        string From(int player) => HeldTrain.Find(train, player).Single(f => f.Cause == HoldCause.BrokenPipe).Text;
        Assert.StartsWith("Brake pipe cock shut between C-001 and C-002: ", From(1));
        Assert.StartsWith("Brake pipe cock shut between C-001 and C-002: ", From(2));
        Assert.StartsWith("Brake pipe cock shut between C-001 and C-002 (next car): ", From(0));
        Assert.StartsWith("Brake pipe cock shut between C-001 and C-002 (next car): ", From(3));
    }

    [Fact]
    public void ACarTheModelDoesNotRunIsPassedOver()
    {
        var train = new[] { new HeldTrainCar { Name = "X-1" }, new HeldTrainCar { Name = "X-2", HandBrake = 1 } };
        Assert.Equal(new[] { HoldCause.HandBrake }, Causes(train));
    }
}
