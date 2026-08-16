using Jellyfin.Plugin.TrickplayMonitor.Services;

namespace Jellyfin.Plugin.TrickplayMonitor.Tests;

public sealed class TrickplayIntegrityServiceTests
{
    [Theory]
    [InlineData(720, 10, 10, 8)]
    [InlineData(100, 10, 10, 1)]
    [InlineData(101, 10, 10, 2)]
    [InlineData(0, 10, 10, 0)]
    [InlineData(100, 0, 10, 0)]
    public void ExpectedTileCountMatchesMetadataLayout(
        int thumbnailCount,
        int tileWidth,
        int tileHeight,
        int expected)
    {
        Assert.Equal(
            expected,
            TrickplayIntegrityService.GetExpectedTileCount(thumbnailCount, tileWidth, tileHeight));
    }
}
