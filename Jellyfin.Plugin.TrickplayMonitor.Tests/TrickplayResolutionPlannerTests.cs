using Jellyfin.Plugin.TrickplayMonitor.Services;

namespace Jellyfin.Plugin.TrickplayMonitor.Tests;

public sealed class TrickplayResolutionPlannerTests
{
    [Fact]
    public void OneConfiguredWidthProducesOneTarget()
    {
        Assert.Equal([320], TrickplayResolutionPlanner.GetEffectiveWidths([320], 1920));
    }

    [Fact]
    public void WidthsAreEvenCappedAndDeduplicated()
    {
        Assert.Equal(
            [320, 478],
            TrickplayResolutionPlanner.GetEffectiveWidths([321, 640, 960], 479));
    }

    [Fact]
    public void ParsedWidthTakesPrecedence()
    {
        Assert.Equal(
            478,
            TrickplayResolutionPlanner.GetCurrentWidth(478, [320, 478], new HashSet<int> { 320 }));
    }

    [Fact]
    public void ConfiguredFilterWidthFallsBackToSourceCappedTarget()
    {
        Assert.Equal(
            478,
            TrickplayResolutionPlanner.GetCurrentWidth(640, [320, 478], new HashSet<int> { 320 }));
    }

    [Fact]
    public void FirstMissingWidthIsCurrentWhenFilterOmitsSize()
    {
        Assert.Equal(
            640,
            TrickplayResolutionPlanner.GetCurrentWidth(null, [320, 640, 960], new HashSet<int> { 320 }));
    }

    [Fact]
    public void AmbiguousCompletedMultiWidthSetReturnsUnknown()
    {
        Assert.Null(
            TrickplayResolutionPlanner.GetCurrentWidth(null, [320, 640], new HashSet<int> { 320, 640 }));
    }

}
