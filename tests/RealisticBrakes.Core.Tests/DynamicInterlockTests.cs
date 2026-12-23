using RealisticBrakes.Core;

namespace RealisticBrakes.Core.Tests;

/// <summary>The dynamic brake interlock (<see cref="LocomotiveBrake.DynamicInterlock"/>, tracker #482).</summary>
public class DynamicInterlockTests
{
    private static Rig Braking(bool american)
    {
        var rig = american
            ? new Rig(10, american: true, engine: LocomotiveBrakeSpec.American(), driver: DriverBrakeValveSpec.American())
            : new Rig(10);
        rig.Engine.DynamicInterlock = true;
        rig.Service(1.0);
        rig.Run(40);
        return rig;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheTrainBrakesAndTheEngineDoesNot(bool american)
    {
        var rig = Braking(american);
        Assert.True(rig.Rear.CylinderGauge > 1.0 * Air.Bar);
        Assert.InRange(rig.Engine.Cylinder.GaugeBar, -0.001, 0.02);
        // A further reduction is held off as well.
        rig.Service(1.4);
        rig.Run(30);
        Assert.InRange(rig.Engine.Cylinder.GaugeBar, -0.001, 0.02);
    }

    [Fact]
    public void TheIndependentStillWorks()
    {
        var rig = Braking(false);
        rig.Engine.Independent = 1;
        rig.Run(10);
        Assert.True(rig.Engine.Cylinder.GaugeBar > 3.5);
    }

    [Fact]
    public void AnApplicationAlreadyOnIsLetOffAsTheDynamicBrakeComesOn()
    {
        var rig = new Rig(10);
        rig.Service(1.0);
        rig.Run(40);
        Assert.True(rig.Engine.Cylinder.GaugeBar > 1);
        rig.Engine.DynamicInterlock = true;
        rig.Run(10);
        Assert.InRange(rig.Engine.Cylinder.GaugeBar, -0.001, 0.02);
        Assert.True(rig.Rear.CylinderGauge > 1.0 * Air.Bar);
    }

    [Fact]
    public void WhatWasLetOffStaysOffAndAFurtherReductionApplies()
    {
        var rig = Braking(false);
        rig.Engine.DynamicInterlock = false;
        rig.Run(20);
        Assert.InRange(rig.Engine.Cylinder.GaugeBar, -0.001, 0.02);
        rig.Service(1.4);
        rig.Run(20);
        Assert.True(rig.Engine.Cylinder.GaugeBar > 0.5);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnEmergencyAppliesTheEngineAndMayBeBailedByHand(bool american)
    {
        var rig = Braking(american);
        rig.Valve.Position = DriverValvePosition.Emergency;
        rig.Run(15);
        Assert.True(rig.Engine.Cylinder.GaugeBar > 3, $"{rig.Engine.Cylinder.GaugeBar:0.00} bar");
        rig.Engine.BailOff();
        rig.Run(10);
        Assert.InRange(rig.Engine.Cylinder.GaugeBar, -0.001, 0.02);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnEmergencyAppliesTheEngineWithTheDynamicBrakeLetGoSince(bool american)
    {
        // A review, 2026-12-21: with the dynamic brake off again, what the interlock had let off stayed off in an emergency.
        var rig = american
            ? new Rig(10, american: true, engine: LocomotiveBrakeSpec.American(), driver: DriverBrakeValveSpec.American())
            : new Rig(10);
        rig.Engine.DynamicInterlock = true;
        rig.Service(1.5);
        rig.Run(40);
        rig.Engine.DynamicInterlock = false;
        rig.Run(5);
        Assert.InRange(rig.Engine.Cylinder.GaugeBar, -0.001, 0.02);
        rig.Valve.Position = DriverValvePosition.Emergency;
        rig.Run(15);
        Assert.True(rig.Engine.Cylinder.GaugeBar > 3, $"{rig.Engine.Cylinder.GaugeBar:0.00} bar");
    }

    [Fact]
    public void ATrailingEngineAppliesInAnEmergencyFromThePipe()
    {
        var rig = Braking(false);
        rig.Engine.DynamicInterlock = false;
        rig.Run(5);
        rig.Valve.CutIn = false;
        rig.Rear.PipeLeak = new Orifice(25);
        rig.Run(20);
        Assert.True(rig.Engine.Cylinder.GaugeBar > 3, $"{rig.Engine.Cylinder.GaugeBar:0.00} bar");
    }

    [Fact]
    public void AHandsBailOfAnEmergencyStandsThroughAReloadWithTheDynamicBrakeOn()
    {
        var rig = Braking(false);
        rig.Valve.Position = DriverValvePosition.Emergency;
        rig.Run(15);
        rig.Engine.BailOff();
        rig.Run(5);
        Assert.Equal(0, rig.Engine.InterlockBailed);
        // As SavedAir restores them.
        var (bailed, interlock) = (rig.Engine.BailedOff, rig.Engine.InterlockBailed);
        rig.Engine.BailedOff = bailed;
        rig.Engine.InterlockBailed = interlock;
        rig.Engine.DynamicInterlock = false;
        rig.Run(1);
        rig.Engine.DynamicInterlock = true;
        rig.Run(10);
        Assert.InRange(rig.Engine.Cylinder.GaugeBar, -0.001, 0.02);
    }

    [Fact]
    public void AReleaseClearsIt()
    {
        var rig = Braking(false);
        rig.Valve.Position = DriverValvePosition.Running;
        rig.Run(200);
        rig.Engine.DynamicInterlock = false;
        Assert.Equal(0, rig.Engine.BailedOff, 3);
        rig.Service(1.0);
        rig.Run(40);
        Assert.True(rig.Engine.Cylinder.GaugeBar > 1);
    }
}
