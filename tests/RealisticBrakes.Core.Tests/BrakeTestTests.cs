using RealisticBrakes.Core;

namespace RealisticBrakes.Core.Tests;

/// <summary>The brake test before departure (<see cref="BrakeTest"/>, tracker #479).</summary>
public class BrakeTestTests
{
    private static HeldTrainCar[] Train(IReadOnlyList<CarBrake> cars, BrakeLine line) =>
        cars.Select((c, i) => new HeldTrainCar { Name = i == 0 ? "L-001" : $"C-{i:000}", Brake = c, Line = line }).ToArray();

    // Runs the train until the test leaves the stage or the limit passes, looking each half second.
    private static void Until(BrakeTest test, HeldTrainCar[] train, Action<double> run, double limit)
    {
        var stage = test.At;
        for (var t = 0.0; t < limit && test.At == stage; t += 0.5)
        {
            run(0.5);
            test.Watch(train, 0, 0.5);
        }
    }

    // A full test with the driver doing as told.
    private static BrakeTest Whole(Rig rig, HeldTrainCar[] train)
    {
        var test = new BrakeTest(train);
        Until(test, train, rig.Run, 900);
        rig.Service(1.5);
        Until(test, train, rig.Run, 300);
        rig.Valve.Position = DriverValvePosition.Running;
        Until(test, train, rig.Run, 600);
        return test;
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(15, false)]
    [InlineData(50, false)]
    [InlineData(15, true)]
    [InlineData(50, true)]
    public void ASoundTrainPasses(int cars, bool american)
    {
        var rig = new Rig(cars, american: american);
        var test = Whole(rig, Train(rig.Cars, rig.Line));
        Assert.Equal(BrakeTest.Stage.Passed, test.At);
        Assert.Equal(cars == 1 ? "Brake test passed: the car braked and released" : $"Brake test passed: all {cars} cars braked and released", test.Text);
    }

    [Fact]
    public void AColdTrainChargesFirst()
    {
        var rig = new Rig(15, charged: false);
        var train = Train(rig.Cars, rig.Line);
        var test = new BrakeTest(train);
        rig.Run(60);
        test.Watch(train, 0, 0.5);
        Assert.Equal(BrakeTest.Stage.Charge, test.At);
        Assert.StartsWith("Brake test, charging: ", test.Text);
        Assert.Equal(BrakeTest.Stage.Passed, Whole(rig, train).At);
    }

    [Fact]
    public void TheDriverMayTakeTheirTimeOverTheHandle()
    {
        var rig = new Rig(5);
        var train = Train(rig.Cars, rig.Line);
        var test = new BrakeTest(train);
        test.Watch(train, 0, 0.5);
        Assert.Equal(BrakeTest.Stage.Apply, test.At);
        for (var i = 0; i < 600; i++)
            test.Watch(train, 0, 1);
        Assert.Equal(BrakeTest.Stage.Apply, test.At);
        Assert.Equal("Brake test: make a full service application", test.Text);
        rig.Service(1.5);
        rig.Run(60);
        test.Watch(train, 0, 0.5);
        Assert.Equal(BrakeTest.Stage.Release, test.At);
        for (var i = 0; i < 600; i++)
            test.Watch(train, 0, 1);
        Assert.Equal("Brake test: all 5 cars braked. Now release", test.Text);
    }

    [Fact]
    public void CarsBehindAShutCockFailItAndTheCockIsNamed()
    {
        var rig = new Rig(10);
        var front = new BrakeLine(rig.Cars.Take(5).ToList(), Rig.Geometry);
        var rear = new BrakeLine(rig.Cars.Skip(5).ToList(), Rig.Geometry);
        var train = Train(rig.Cars, front);
        for (var i = 5; i < train.Length; i++)
            train[i].Line = rear;
        train[4].ToNext = PipeBreak.CockShut;
        void Run(double seconds)
        {
            for (var t = 0.0; t < seconds; t += Rig.Frame)
            {
                front.Advance(Rig.Frame);
                rear.Advance(Rig.Frame);
            }
        }
        var test = new BrakeTest(train);
        Until(test, train, Run, 60);
        rig.Service(1.5);
        Until(test, train, Run, 200);
        Assert.Equal(BrakeTest.Stage.Failed, test.At);
        Assert.Equal("Brake test failed: 6 of 10 cars didn't brake: C-005 (5 cars away), C-006, C-007 and 3 more\n"
            + "Brake pipe cock shut between C-004 and C-005 (4 cars away)", test.Text);
        // Started from the last car, whose own pipe has no brake valve, it goes by the engine's all the same.
        test = new BrakeTest(train);
        test.Watch(train, 10, 0.5);
        Assert.NotEqual(BrakeTest.Stage.Stopped, test.At);
    }

    [Fact]
    public void ACarHeldByItsRetainerFailsTheRelease()
    {
        var rig = new Rig(5, american: true);
        rig.Cars[3].ControlValve!.Retainer = Retainer.HighPressure;
        var test = Whole(rig, Train(rig.Cars, rig.Line));
        Assert.Equal(BrakeTest.Stage.Failed, test.At);
        Assert.StartsWith("Brake test failed: 1 of 5 cars didn't release: C-003 (3 cars away)\nRetainer set", test.Text);
    }

    [Fact]
    public void ACutOutCarIsLeftOutAndSaid()
    {
        var rig = new Rig(5);
        rig.Cars[2].Distributor!.Isolated = true;
        // Cut out charged, it brakes itself until it's bled.
        rig.Cars[2].Distributor!.PullRelease();
        var train = Train(rig.Cars, rig.Line);
        train[4].HandBrake = 1;
        var test = Whole(rig, train);
        Assert.Equal(BrakeTest.Stage.Passed, test.At);
        Assert.Equal("Brake test passed: all 4 cars braked and released. 1 car is cut out and wasn't tested\nHand brake on: C-004 (4 cars away)"
            + "\nUnder 85 % of the cars brake: too few to leave with", test.Text);
    }

    [Fact]
    public void ABleedHandleOrACabooseValveIsNoAnswer()
    {
        // A review, 2026-12-21: bled with the train brake still on, a car passed as released.
        var rig = new Rig(1);
        var train = Train(rig.Cars, rig.Line);
        var test = new BrakeTest(train);
        test.Watch(train, 0, 0.5);
        Assert.Equal(BrakeTest.Stage.Apply, test.At);
        rig.Front.CabooseValve = 1;
        Until(test, train, rig.Run, 20);
        Assert.True(rig.Front.CylinderGauge > Air.Bar);
        Assert.Equal(BrakeTest.Stage.Apply, test.At);
        rig.Front.CabooseValve = 0;
        rig.Service(1.5);
        Until(test, train, rig.Run, 60);
        Assert.Equal(BrakeTest.Stage.Release, test.At);
        // The pipe steady first: bled as it surges back, the car would go on again as it settles.
        rig.Run(60);
        rig.Front.Valve!.PullRelease();
        // A goods car takes up to a minute to let go of its cylinder.
        Until(test, train, rig.Run, 150);
        Assert.True(rig.Front.CylinderGauge < 0.1 * Air.Bar, $"{rig.Front.CylinderGauge / Air.Bar} bar left");
        Assert.Equal("Brake test: the car braked. Now release", test.Text);
        rig.Valve.Position = DriverValvePosition.Running;
        Until(test, train, rig.Run, 200);
        Assert.Equal(BrakeTest.Stage.Failed, test.At);
        Assert.Equal("Brake test failed: 1 of 1 car didn't release: C-001 (next car)\nLet go by the bleed handle, not the brake valve: test again", test.Text);
    }

    [Fact]
    public void ADriverQuickToReleaseWithAFillingStrokePasses()
    {
        var rig = new Rig(2);
        var train = Train(rig.Cars, rig.Line);
        var test = new BrakeTest(train);
        Until(test, train, rig.Run, 60);
        rig.Service(1.5);
        Until(test, train, rig.Run, 120);
        Assert.Equal(BrakeTest.Stage.Release, test.At);
        rig.Valve.Position = DriverValvePosition.Fill;
        rig.Run(3);
        test.Watch(train, 0, 3);
        rig.Valve.Position = DriverValvePosition.Running;
        Until(test, train, rig.Run, 200);
        Assert.Equal(BrakeTest.Stage.Passed, test.At);
    }

    [Fact]
    public void AFailureDoesNotBlameAnotherPipesOpenCock()
    {
        // The front car's retainer holds it; a car behind a shut cock, cut out, has its far cock open.
        var rig = new Rig(1, american: true);
        rig.Front.ControlValve!.Retainer = Retainer.HighPressure;
        var behind = new CarBrake(15, Rig.Geometry, new AarControlValve { Isolated = true });
        var other = new BrakeLine(new List<CarBrake> { behind }, Rig.Geometry);
        var train = Train(rig.Cars, rig.Line).Concat(Train(new List<CarBrake> { behind }, other)).ToArray();
        train[1].ToNext = PipeBreak.CockShut;
        train[2].Name = "C-002";
        train[2].OpenCock = true;
        var test = Whole(rig, train);
        Assert.Equal(BrakeTest.Stage.Failed, test.At);
        Assert.Contains("retain", test.Text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("C-002", test.Text);
    }

    [Fact]
    public void CuttingACarInOrOutEndsIt()
    {
        var rig = new Rig(3, american: true);
        rig.Cars[2].Valve!.Isolated = true;
        var train = Train(rig.Cars, rig.Line);
        var test = new BrakeTest(train);
        test.Watch(train, 0, 0.5);
        rig.Cars[2].Valve!.Isolated = false;
        test.Watch(train, 0, 0.5);
        Assert.Equal("Brake test stopped: C-002 was cut in", test.Text);
    }

    [Fact]
    public void ACutOutCarStillBrakedIsSaidEvenWhenTheRestPass()
    {
        var rig = new Rig(3);
        rig.Service(1.5);
        rig.Run(60);
        rig.Cars[2].Valve!.Isolated = true;
        rig.Valve.Position = DriverValvePosition.Running;
        rig.Run(200);
        var test = Whole(rig, Train(rig.Cars, rig.Line));
        Assert.Equal(BrakeTest.Stage.Passed, test.At);
        Assert.Contains("1 car is cut out and wasn't tested\nCut out with the brake still on: C-002", test.Text);
    }

    [Fact]
    public void OneSlowDirectRetainerOnALongTrainStillPasses()
    {
        var rig = new Rig(30, american: true);
        rig.Cars[4].ControlValve!.Retainer = Retainer.SlowDirect;
        var test = Whole(rig, Train(rig.Cars, rig.Line));
        Assert.True(test.At == BrakeTest.Stage.Passed, test.Text);
    }

    [Fact]
    public void AnAmericanEmergencyIsWaitedOut()
    {
        var rig = new Rig(10, american: true);
        var train = Train(rig.Cars, rig.Line);
        var test = new BrakeTest(train);
        test.Watch(train, 0, 0.5);
        rig.Valve.Position = DriverValvePosition.Emergency;
        Until(test, train, rig.Run, 60);
        Assert.Equal(BrakeTest.Stage.Release, test.At);
        rig.Valve.Position = DriverValvePosition.Running;
        Until(test, train, rig.Run, 600);
        Assert.True(test.At == BrakeTest.Stage.Passed, test.Text);
    }

    [Fact]
    public void LettingGoTooEarlyChargesAndAsksAgain()
    {
        var rig = new Rig(40);
        var train = Train(rig.Cars, rig.Line);
        var test = new BrakeTest(train);
        test.Watch(train, 0, 0.5);
        rig.Service(1.5);
        rig.Run(1);
        test.Watch(train, 0, 0.5);
        Assert.StartsWith("Brake test, applying: ", test.Text);
        rig.Valve.Position = DriverValvePosition.Running;
        rig.Run(0.5);
        test.Watch(train, 0, 0.5);
        Assert.Equal(BrakeTest.Stage.Charge, test.At);
        Assert.StartsWith("Brake test, released before every car had braked: charging", test.Text);
        Assert.Equal(BrakeTest.Stage.Passed, Whole(rig, train).At);
    }

    [Fact]
    public void AFailureNamesWhatHoldsTheCarsThatFailed()
    {
        // The engine's independent, on to hold the train meanwhile, isn't why a car's retainer holds it.
        var rig = new Rig(5, american: true);
        rig.Engine.Independent = 1;
        rig.Cars[3].ControlValve!.Retainer = Retainer.HighPressure;
        var test = Whole(rig, Train(rig.Cars, rig.Line));
        Assert.Equal(BrakeTest.Stage.Failed, test.At);
        Assert.Contains("\nRetainer set: C-003", test.Text);
    }

    [Fact]
    public void AVacuumTrainPasses()
    {
        foreach (var admission in new[] { true, false })
        {
            var rig = new VacuumRig(20, 10, directAdmission: admission);
            var train = Train(rig.Cars, rig.Line);
            var test = new BrakeTest(train);
            Until(test, train, rig.Run, 200);
            rig.Engine.Position = VacuumValvePosition.Emergency;
            Until(test, train, rig.Run, 400);
            rig.Engine.Position = VacuumValvePosition.Release;
            Until(test, train, rig.Run, 60);
            rig.Engine.Position = VacuumValvePosition.Running;
            Until(test, train, rig.Run, 900);
            Assert.True(test.At == BrakeTest.Stage.Passed, test.Text);
        }
    }

    [Fact]
    public void ItStopsWhenTheTrainChangesOrHasNothingToTest()
    {
        var rig = new Rig(5);
        var train = Train(rig.Cars, rig.Line);
        var test = new BrakeTest(train);
        test.Watch(train.Take(4).ToArray(), 0, 0.5);
        Assert.Equal("Brake test stopped: the train changed", test.Text);
        var light = Train(new Rig(0).Cars, new BrakeLine(rig.Cars.Take(1).ToList(), Rig.Geometry));
        test = new BrakeTest(light);
        test.Watch(light, 0, 0.5);
        Assert.Equal(BrakeTest.Stage.Stopped, test.At);
        rig.Valve.CutIn = false;
        test = new BrakeTest(train);
        test.Watch(train, 0, 0.5);
        Assert.Equal("Brake test stopped: no brake valve is cut in on this train", test.Text);
    }
}
