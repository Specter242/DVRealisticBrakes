using RealisticBrakes.Core;

namespace RealisticBrakes.Core.Tests;

/// <summary>The DE6's handle: 12 stock notches, 14 widened.</summary>
public class SelfLappingHandleTests
{
    private static readonly WidenedHandle Handle = WidenedHandle.SelfLapping(12);

    [Fact]
    public void ItGainsANotchAtEachEnd() => Assert.Equal(14, Handle.Notches);

    [Fact]
    public void TheNewEndsAreTheFillingStrokeAndEmergency()
    {
        Assert.Equal(HandleZone.Fill, Handle.Zone(0, 1.0));
        Assert.Equal(HandleZone.Travel, Handle.Zone(1, 0));
        Assert.Equal(HandleZone.Travel, Handle.Zone(12, 0));
        Assert.Equal(HandleZone.Emergency, Handle.Zone(13, 0));
    }

    [Fact]
    public void AMomentPastReleaseIsStillRelease()
    {
        // A scroll's overshoot rests there 0.3 s before the game's spring takes the handle back.
        Assert.Equal(HandleZone.Travel, Handle.Zone(0, 0));
        Assert.Equal(HandleZone.Travel, Handle.Zone(0, 0.3));
        Assert.Equal(HandleZone.Fill, Handle.Zone(0, WidenedHandle.FillHoldTime));
        Assert.True(Handle.SpringsBack);
    }

    [Fact]
    public void TheStockNotchesKeepTheirStockValues()
    {
        for (var stock = 0; stock < 12; stock++)
            Assert.Equal(stock / 11f, Handle.StockValue(stock + 1), 5);
    }

    [Fact]
    public void TheNewNotchesReadAsReleaseAndFullService()
    {
        Assert.Equal(0f, Handle.StockValue(0));
        Assert.Equal(1f, Handle.StockValue(13));
    }

    [Fact]
    public void AStockValueSetFromOutsideLandsOnTheStockNotchesOnly()
    {
        // Saves, the remote, multiple-unit cables, and AI drivers set the stock value: never a filling stroke or an emergency.
        Assert.Equal(1, Handle.NotchFor(0f));
        Assert.Equal(12, Handle.NotchFor(1f));
        Assert.Equal(1 / 13f, Handle.HandleValue(0f), 5);
        Assert.Equal(12 / 13f, Handle.HandleValue(1f), 5);
        Assert.Equal(6.5f / 13f, Handle.HandleValue(0.5f), 5);
    }

    [Fact]
    public void ValuesRoundTripThroughTheHandle()
    {
        for (var stock = 0; stock < 12; stock++)
        {
            var value = stock / 11f;
            Assert.Equal(value, Handle.StockValue(Handle.NotchFor(value)), 5);
        }
    }

    [Fact]
    public void AHandleWithoutTravelIsRefused() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => WidenedHandle.SelfLapping(1));
}

/// <summary>The DE6's handle on American equipment: the 26-L has no filling stroke, so emergency only.</summary>
public class AmericanSelfLappingHandleTests
{
    private static readonly WidenedHandle Handle = WidenedHandle.SelfLapping(12, fillingStroke: false);

    [Fact]
    public void ItGainsEmergencyOnly()
    {
        Assert.Equal(13, Handle.Notches);
        Assert.False(Handle.ReleaseNotch);
        Assert.False(Handle.SpringsBack);
    }

    [Fact]
    public void ReleaseIsTheFirstNotchAndNeverFills()
    {
        Assert.Equal(HandleZone.Travel, Handle.Zone(0, 10));
        Assert.Equal(0f, Handle.StockValue(0));
        Assert.Equal(HandleZone.Emergency, Handle.Zone(12, 0));
    }

    [Fact]
    public void TheStockNotchesKeepTheirStockValues()
    {
        for (var stock = 0; stock < 12; stock++)
        {
            Assert.Equal(stock / 11f, Handle.StockValue(stock), 5);
            Assert.Equal(stock, Handle.NotchFor(stock / 11f));
        }
        Assert.Equal(1f, Handle.StockValue(12));
        Assert.Equal(0f, Handle.HandleValue(0f));
        Assert.Equal(11 / 12f, Handle.HandleValue(1f), 5);
    }
}

/// <summary>The S282's handle: running, lap, service, and emergency, with release added before running.</summary>
public class ManualLapHandleTests
{
    private static readonly WidenedHandle Handle = WidenedHandle.ManualLap(4);

    [Fact]
    public void ItGainsReleaseOnly()
    {
        Assert.Equal(5, Handle.Notches);
        Assert.False(Handle.EmergencyNotch);
    }

    [Fact]
    public void ReleaseIsAtOnceAndStays()
    {
        Assert.Equal(HandleZone.Fill, Handle.Zone(0, 0));
        Assert.False(Handle.SpringsBack);
    }

    [Fact]
    public void TheStockPositionsKeepTheirStockValues()
    {
        // Running, lap, service, emergency: the game's zones read from these.
        Assert.Equal(0f, Handle.StockValue(1));
        Assert.Equal(1 / 3f, Handle.StockValue(2), 5);
        Assert.Equal(2 / 3f, Handle.StockValue(3), 5);
        Assert.Equal(1f, Handle.StockValue(4));
        Assert.Equal(HandleZone.Travel, Handle.Zone(4, 0));
    }

    [Fact]
    public void ReleaseReadsAsRunning() => Assert.Equal(0f, Handle.StockValue(0));

    [Fact]
    public void AStockValueSetFromOutsideNeverLandsInRelease()
    {
        Assert.Equal(1, Handle.NotchFor(0f));
        Assert.Equal(4, Handle.NotchFor(1f));
        Assert.Equal(0.25f, Handle.HandleValue(0f), 5);
        Assert.Equal(1f, Handle.HandleValue(1f), 5);
    }
}

/// <summary>The S282's handle on American equipment: the H-6's release, running, holding, lap, service, and emergency.</summary>
public class HoldingHandleTests
{
    private static readonly WidenedHandle Handle = WidenedHandle.ManualLap(4, holding: true);

    [Fact]
    public void ReleaseIsImmediateAndLatchesByDefault()
    {
        Assert.False(Handle.SpringsBack);
        Assert.Equal(HandleZone.Fill, Handle.Zone(0, 0));
        Assert.Equal(HandleZone.Fill, Handle.Zone(0, 1));
    }

    [Fact]
    public void OptionalSpringChangesOnlyH6Release()
    {
        var sprung = WidenedHandle.ManualLap(4, holding: true, h6ReleaseSpring: true);
        Assert.True(sprung.SpringsBack);
        Assert.Equal(HandleZone.Travel, sprung.Zone(0, 0));
        Assert.Equal(HandleZone.Travel, sprung.Zone(0, 0.3));
        Assert.Equal(HandleZone.Fill, sprung.Zone(0, 0.4));
        Assert.Equal(Handle.Notches, sprung.Notches);
        for (var notch = 1; notch < Handle.Notches; notch++)
        {
            Assert.Equal(Handle.Zone(notch, 0), sprung.Zone(notch, 0));
            Assert.Equal(Handle.StockValue(notch), sprung.StockValue(notch));
        }
        var other = WidenedHandle.ManualLap(4, h6ReleaseSpring: true);
        Assert.False(other.SpringsBack);
        Assert.Equal(HandleZone.Fill, other.Zone(0, 0));
    }

    [Fact]
    public void RunningHoldingAndLapKeepTheirPositions()
    {
        Assert.Equal(HandleZone.Travel, Handle.Zone(1, 1));
        Assert.Equal(HandleZone.Holding, Handle.Zone(2, 0));
        Assert.Equal(HandleZone.Travel, Handle.Zone(3, 0));
    }

    [Fact]
    public void OneStepPastServiceStillAppliesAndTheNextDumpsImmediately()
    {
        Assert.Equal(7, Handle.Notches);
        Assert.False(Handle.EmergencyNotch); // Emergency is still the stock end stop.
        Assert.Equal(0f, Handle.StockValue(0));
        Assert.Equal(0f, Handle.StockValue(1));
        Assert.Equal(0f, Handle.StockValue(2));
        Assert.Equal(1 / 3f, Handle.StockValue(3), 5);
        Assert.Equal(2 / 3f, Handle.StockValue(4), 5);
        Assert.Equal(Handle.StockValue(4), Handle.StockValue(5));
        Assert.Equal(HandleZone.Travel, Handle.Zone(5, 10));
        Assert.Equal(1f, Handle.StockValue(6));
        Assert.Equal(HandleZone.Travel, Handle.Zone(6, 0));
        Assert.Equal(new[] { 1, 3, 4, 6 }, Enumerable.Range(0, 4).Select(Handle.NotchOf));
        Assert.Equal(1f, Handle.HandleValue(0.91f));
    }

    [Theory]
    [InlineData(4, 3)]
    [InlineData(11, 10)] // Exactly 0.9 is service.
    [InlineData(24, 21)] // Several emergency notches on a fine custom handle.
    public void GuardPrecedesTheFirstEmergencyAndStockCommandsSkipIt(int count, int firstEmergency)
    {
        var layout = WidenedHandle.ManualLap(count, holding: true);
        var emergency = layout.NotchOf(firstEmergency);
        Assert.Equal(emergency - 2, layout.NotchOf(firstEmergency - 1));
        Assert.Equal(layout.StockValue(emergency - 2), layout.StockValue(emergency - 1));
        Assert.InRange(layout.StockValue(emergency - 1), 0.51f, 0.9f);
        Assert.True(layout.StockValue(emergency) > 0.9f);
        for (var stock = 0; stock < count; stock++)
        {
            var value = stock / (float)(count - 1);
            var notch = layout.NotchFor(value);
            Assert.Equal(layout.NotchOf(stock), notch);
            Assert.Equal(value, layout.StockValue(notch), 5);
            Assert.Equal(notch / (float)(layout.Notches - 1), layout.HandleValue(value), 5);
        }
    }
}
