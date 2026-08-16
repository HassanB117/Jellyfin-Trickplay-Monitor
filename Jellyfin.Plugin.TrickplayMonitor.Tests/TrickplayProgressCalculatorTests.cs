using Jellyfin.Plugin.TrickplayMonitor.Services;

namespace Jellyfin.Plugin.TrickplayMonitor.Tests;

public sealed class TrickplayProgressCalculatorTests
{
    [Theory]
    [InlineData(0, 1000, 0D)]
    [InlineData(500, 1000, 50D)]
    [InlineData(1000, 1000, 100D)]
    [InlineData(1200, 1000, 100D)]
    public void CalculateProgressReturnsBoundedPercentage(long generated, long expected, double result)
    {
        Assert.Equal(result, TrickplayProgressCalculator.CalculateProgress(generated, expected));
    }

    [Fact]
    public void CalculateProgressReturnsNullForUnknownExpectedCount()
    {
        Assert.Null(TrickplayProgressCalculator.CalculateProgress(10, null));
        Assert.Null(TrickplayProgressCalculator.CalculateProgress(10, 0));
    }

    [Fact]
    public void EstimateExpectedFramesUsesRuntimeAndFps()
    {
        Assert.Equal(
            967,
            TrickplayProgressCalculator.EstimateExpectedFrames(
                TimeSpan.FromSeconds(9660.1).Ticks,
                0.1D));
    }

    [Theory]
    [InlineData(0D)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void EstimateExpectedFramesRejectsInvalidRate(double fps)
    {
        Assert.Null(TrickplayProgressCalculator.EstimateExpectedFrames(TimeSpan.FromHours(1).Ticks, fps));
    }

    [Fact]
    public void CalculateEtaRequiresPositiveMeasuredRate()
    {
        Assert.Equal(50D, TrickplayProgressCalculator.CalculateEta(50, 100, 1D));
        Assert.Null(TrickplayProgressCalculator.CalculateEta(50, 100, 0D));
        Assert.Null(TrickplayProgressCalculator.CalculateEta(50, 100, null));
        Assert.Null(TrickplayProgressCalculator.CalculateEta(50, null, 1D));
    }
}
