using RealisticBrakes.Core;

namespace RealisticBrakes.Core.Tests;

/// <summary>
/// Which tenders brake with their engine and which as cars (<see cref="TenderRole"/>; tracker #240, the Tank Car Aux
/// Tender, Nexus 1255).
/// </summary>
public class TenderRoleTests
{
    [Theory]
    [InlineData("Aux_Tender", true)]
    [InlineData("LocoS282B", false)]
    [InlineData("LLAuxTender", false)]
    public void OnlyTheDedicatedWaterCarBypassesEngineFollowing(string typeId, bool alwaysCar) =>
        Assert.Equal(alwaysCar, TenderRole.AlwaysBrakesAsCar(typeId));

    [Fact]
    public void AnEnginesOwnTenderFollowsItsEngine() => Assert.True(TenderRole.FollowsEngine(frontCoupled: true, frontIsEngine: true));

    [Fact]
    public void AnAuxiliaryTenderBehindTheTenderBrakesAsACar() =>
        Assert.False(TenderRole.FollowsEngine(frontCoupled: true, frontIsEngine: false));

    [Fact]
    public void ATenderWithNothingAtItsFrontKeepsFollowing() => Assert.True(TenderRole.FollowsEngine(frontCoupled: false, frontIsEngine: false));

    /// <summary>
    /// The aux tender as a car: on a train of cars it releases with the rest, where a copy of the tender ahead held the
    /// engine's cylinders.
    /// </summary>
    [Theory]
    [InlineData(BrakingMode.Goods)]
    [InlineData(BrakingMode.Passenger)]
    public void AnAuxiliaryTenderWithItsOwnValveReleasesWithTheTrain(BrakingMode mode)
    {
        // The engine, its tender (a copy: no valve), the aux tender with its own distributor, and two cars.
        var engine = new LocomotiveBrake(new LocomotiveBrakeSpec { MainReservoirVolume = 2.0 }, new DriverBrakeValve());
        var geometry = PipeGeometry.Uic();
        var aux = new CarBrake(12, geometry, new UicDistributor { Mode = mode });
        var cars = new List<CarBrake>
        {
            new(20, geometry, locomotive: engine),
            new(10, geometry),
            aux,
            new(15, geometry, new UicDistributor { Mode = mode }),
            new(15, geometry, new UicDistributor { Mode = mode }),
        };
        foreach (var car in cars)
            car.ChargeTo(Air.FromGaugeBar(5));
        engine.MainReservoir.Pressure = Air.FromAbsoluteBar(9);
        var line = new BrakeLine(cars, geometry);
        void Run(double seconds)
        {
            for (var t = 0.0; t < seconds; t += Rig.Frame)
            {
                engine.CompressorFlow = Air.ToAbsoluteBar(engine.MainReservoir.Pressure) < 9 ? Rig.FreeAir(Rig.CompressorRate) : 0;
                line.Advance(Rig.Frame);
            }
        }
        var valve = engine.DriverValve!;
        valve.Position = DriverValvePosition.Running;
        Run(10);
        valve.Position = DriverValvePosition.Service;
        valve.ServiceReduction = 1.0 * Air.Bar;
        Run(30);
        Assert.True(Air.ToGaugeBar(aux.Valve!.Cylinder.Pressure) > 1.5);
        valve.Position = DriverValvePosition.Running;
        Run(90);
        Assert.True(Air.ToGaugeBar(aux.Valve!.Cylinder.Pressure) < 0.1);
        Assert.True(Air.ToGaugeBar(cars[^1].Valve!.Cylinder.Pressure) < 0.1);
    }
}
