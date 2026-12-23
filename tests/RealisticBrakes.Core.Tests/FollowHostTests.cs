using RealisticBrakes.Core;

namespace RealisticBrakes.Core.Tests;

/// <summary>A multiplayer guest's engine following the pressures the host's game runs (tracker items 150 and 151).</summary>
public class FollowHostTests
{
    private const double Frame = Rig.Frame;

    private static Rig Host() =>
        new(5, american: true, engine: LocomotiveBrakeSpec.EtSteam(), driver: DriverBrakeValveSpec.H6());

    private static LocomotiveBrake Guest(LocomotiveBrakeSpec spec, DriverBrakeValveSpec driver)
    {
        spec.MainReservoirVolume = 2;
        var guest = new LocomotiveBrake(spec, new DriverBrakeValve(driver));
        new CarBrake(20, Rig.Geometry, locomotive: guest).ChargeTo(Air.FromGaugeBar(5));
        return guest;
    }

    private static LocomotiveBrake Guest() => Guest(LocomotiveBrakeSpec.EtSteam(), DriverBrakeValveSpec.H6());

    // The guest's frame: the host's pressures, then its handles, then its own engine's state.
    private static void Follow(Rig host, LocomotiveBrake guest, double seconds)
    {
        for (var t = 0.0; t < seconds; t += Frame)
        {
            host.Run(Frame);
            Mirror(host, guest);
        }
    }

    private static void Mirror(Rig host, LocomotiveBrake guest)
    {
        guest.Cylinder.Pressure = host.Engine.Cylinder.Pressure;
        guest.MainReservoir.Pressure = host.Engine.MainReservoir.Pressure;
        guest.Distributor.AuxiliaryReservoir.Pressure = host.Engine.Distributor.AuxiliaryReservoir.Pressure;
        guest.Distributor.ControlReservoir.Pressure = host.Engine.Distributor.ControlReservoir.Pressure;
        guest.DriverValve!.EqualizingReservoir.Pressure = host.Valve.EqualizingReservoir.Pressure;
        guest.DriverValve.Position = host.Valve.Position;
        guest.DriverValve.ServiceReduction = host.Valve.ServiceReduction;
        guest.Independent = host.Engine.Independent;
        guest.Follow(host.Cars[0].PipeSection.Pressure, Frame);
    }

    [Fact]
    public void TheGuestsEngineHoldsAndBailsWhatTheHostsDoes()
    {
        var host = Host();
        var guest = Guest();
        host.Service(1.0);
        Follow(host, guest, 20);
        Assert.True(guest.AutomaticApplied);
        Assert.InRange(guest.HeldAutomatic, host.Engine.HeldAutomatic - 0.1 * Air.Bar, host.Engine.HeldAutomatic + 0.1 * Air.Bar);
        Assert.InRange(guest.AutomaticCylinder, 2 * Air.Bar, 3.8 * Air.Bar);

        Assert.InRange(guest.BailOffBy(0.5 * Air.Bar), 0.49 * Air.Bar, 0.51 * Air.Bar);
        host.Engine.BailOffBy(0.5 * Air.Bar);
        Assert.True(guest.HeldInRelease);
        Follow(host, guest, 2);
        Assert.False(guest.HeldInRelease);
        Assert.InRange(guest.AutomaticCylinder, host.Engine.AutomaticCylinder - 0.1 * Air.Bar, host.Engine.AutomaticCylinder + 0.1 * Air.Bar);

        host.Valve.Position = DriverValvePosition.Running;
        host.Engine.Independent = 0.25;
        Follow(host, guest, 60);
        Assert.False(guest.AutomaticApplied);
        Assert.Equal(0, guest.BailedOff);
    }

    [Fact]
    public void AGuestJoiningAnAppliedTrainFindsItsEngineApplied()
    {
        var host = Host();
        host.Service(1.0);
        host.Run(30);
        host.Valve.Position = DriverValvePosition.Lap;
        host.Run(5);
        var guest = Guest();
        Follow(host, guest, 3);
        Assert.True(guest.AutomaticApplied);
        Assert.True(guest.BailOffBy(0.5 * Air.Bar) > 0.4 * Air.Bar);
    }

    [Fact]
    public void TheHostsPressuresStayAsGiven()
    {
        var host = Host();
        var guest = Guest();
        host.Service(1.0);
        Follow(host, guest, 5);
        Assert.Equal(host.Engine.Cylinder.Pressure, guest.Cylinder.Pressure, 1);
        Assert.Equal(host.Engine.MainReservoir.Pressure, guest.MainReservoir.Pressure, 1);
        Assert.Equal(host.Engine.Distributor.ControlReservoir.Pressure, guest.Distributor.ControlReservoir.Pressure, 1);
        Assert.Equal(host.Valve.EqualizingReservoir.Pressure, guest.DriverValve!.EqualizingReservoir.Pressure, 1);
    }

    [Fact]
    public void TheHandlesTextFollowsTheGuestsHandles()
    {
        var host = Host();
        var guest = Guest();
        host.Engine.Independent = 1;
        Follow(host, guest, 5);
        Assert.StartsWith("Independent brake: quick application", CabValveText.Independent(guest, true, true));
        host.Engine.Independent = 0.5;
        Follow(host, guest, 1);
        Assert.Matches(@"^Independent brake: lap, [23]\.\d bar", CabValveText.Independent(guest, true, true));
        host.Engine.Independent = 0.25;
        host.Service(1.0);
        host.Valve.Position = DriverValvePosition.Apply;
        Follow(host, guest, 10);
        Assert.StartsWith("Train brake: service", CabValveText.TrainBrake(guest, false));
        Assert.Contains("hold the handle in release", CabValveText.Independent(guest, true, true));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASelfLappingEngineBailsInFullAsTheHosts(bool american)
    {
        var driver = american ? DriverBrakeValveSpec.American() : new DriverBrakeValveSpec();
        var host = new Rig(5, american: american, driver: driver);
        var guest = Guest(new LocomotiveBrakeSpec(), american ? DriverBrakeValveSpec.American() : new DriverBrakeValveSpec());
        host.Service(1.0);
        Follow(host, guest, 20);
        Assert.True(guest.BailOff() > Air.Bar);
        host.Engine.BailOff();
        Follow(host, guest, 5);
        Assert.False(guest.HeldInRelease);
        Assert.InRange(guest.AutomaticCylinder, 0, 0.2 * Air.Bar);
    }

    [Fact]
    public void AVacuumDieselsBailIsFoundAndShrinksWithTheHostsRelease()
    {
        // Tracker #476: the guest's engine never stepped, so its share stayed 0 and a bail found nothing to let off.
        var guest = new VacuumEngine(VacuumEngineSpec.Diesel());
        guest.Follow(Vacuum.FromInches(Vacuum.Working));
        Assert.Equal(0, guest.AutomaticShare, 2);
        guest.Follow(Air.Atmosphere);
        Assert.Equal(1, guest.AutomaticShare, 6);
        Assert.True(guest.BailOff() > 0.9);
        Assert.Equal(1, guest.BailedOff, 6);
        guest.Follow(Vacuum.FromInches(10));
        Assert.InRange(guest.AutomaticShare, 0.1, 0.9);
        Assert.Equal(guest.AutomaticShare, guest.BailedOff, 6);
        guest.Follow(Vacuum.FromInches(Vacuum.Working));
        Assert.Equal(0, guest.BailedOff, 2);
    }
}
