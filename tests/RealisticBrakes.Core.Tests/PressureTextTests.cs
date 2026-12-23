using RealisticBrakes.Core;

namespace RealisticBrakes.Core.Tests;

/// <summary>The unit is one setting for the whole game, so these tests don't run beside others that read the text.</summary>
[CollectionDefinition("Pressure unit", DisableParallelization = true)]
public class PressureUnitCollection
{
}

/// <summary>Bar or psi in the mod's text (<see cref="PressureText"/>, tracker #483).</summary>
[Collection("Pressure unit")]
public class PressureTextTests
{
    [Fact]
    public void TheTextFollowsTheUnit()
    {
        var engine = new LocomotiveBrake(new LocomotiveBrakeSpec(), new DriverBrakeValve(DriverBrakeValveSpec.American()));
        engine.DriverValve!.Position = DriverValvePosition.Service;
        engine.DriverValve.ServiceReduction = 0.7 * Air.Bar;
        engine.Independent = 1;
        Assert.Contains("0.7 bar reduction", CabValveText.TrainBrake(engine, true));
        Assert.Contains("3.8 bar (of 3.8)", CabValveText.Independent(engine, false));
        try
        {
            PressureText.Psi = true;
            Assert.Equal("73 psi", PressureText.Of(5.0 * Air.Bar));
            Assert.Contains("10 psi reduction", CabValveText.TrainBrake(engine, true));
            Assert.Contains("55 psi (of 55)", CabValveText.Independent(engine, false));
        }
        finally
        {
            PressureText.Psi = false;
        }
    }
}
