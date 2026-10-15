using Jellyfin.Plugin.TrickplayMonitor.Services;
using Jellyfin.Database.Implementations.Entities;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Trickplay;
using MediaBrowser.Model.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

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

    [Fact]
    public async Task ReportsMissingAndEmptyTilesSeparately()
    {
        using var fixture = new Fixture(thumbnailCount: 3, tileWidth: 1, tileHeight: 1);
        File.WriteAllBytes(Path.Combine(fixture.Directory, "0.jpg"), [1]);
        File.WriteAllBytes(Path.Combine(fixture.Directory, "1.jpg"), []);

        var report = await fixture.Service.CheckAsync(fixture.ItemId, CancellationToken.None);

        Assert.Equal("Issues", report.Status);
        var resolution = Assert.Single(report.Resolutions);
        Assert.Equal(1, resolution.ExistingTiles);
        Assert.Equal(1, resolution.MissingTiles);
        Assert.Equal(1, resolution.EmptyTiles);
        Assert.True(resolution.CheckComplete);
    }

    [Fact]
    public async Task FilePresenceDoesNotClaimSuccessfulImageDecoding()
    {
        using var fixture = new Fixture(thumbnailCount: 1, tileWidth: 1, tileHeight: 1);
        await File.WriteAllTextAsync(Path.Combine(fixture.Directory, "0.jpg"), "This is not a JPEG");

        var report = await fixture.Service.CheckAsync(fixture.ItemId, CancellationToken.None);

        Assert.Equal("FilesPresent", report.Status);
        Assert.True(Assert.Single(report.Resolutions).Healthy);
    }

    [Fact]
    public async Task InvalidMetadataReportsIncompleteRatherThanCorrupt()
    {
        using var fixture = new Fixture(thumbnailCount: 10, tileWidth: 0, tileHeight: 1);

        var report = await fixture.Service.CheckAsync(fixture.ItemId, CancellationToken.None);

        Assert.Equal("Incomplete", report.Status);
        Assert.False(Assert.Single(report.Resolutions).CheckComplete);
    }

    [Fact]
    public async Task CancellationIsNotReportedAsAnIntegrityFailure()
    {
        using var fixture = new Fixture(thumbnailCount: 10, tileWidth: 1, tileHeight: 1);
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => fixture.Service.CheckAsync(fixture.ItemId, cancellation.Token));
    }

    [Fact]
    public async Task TileCheckStopsAtItsBudgetAndLeavesTheRemainderUnknown()
    {
        using var fixture = new Fixture(thumbnailCount: 10001, tileWidth: 1, tileHeight: 1);

        var report = await fixture.Service.CheckAsync(fixture.ItemId, CancellationToken.None);

        var resolution = Assert.Single(report.Resolutions);
        Assert.Equal(10000, resolution.CheckedTiles);
        Assert.Equal(10000, resolution.MissingTiles);
        Assert.Equal(10001, resolution.ExpectedTiles);
        Assert.False(resolution.CheckComplete);
        Assert.Contains("unknown", resolution.Diagnostic, StringComparison.Ordinal);
    }

    private sealed class Fixture : IDisposable
    {
        public Fixture(int thumbnailCount, int tileWidth, int tileHeight)
        {
            System.IO.Directory.CreateDirectory(Directory);
            var item = new Folder { Id = ItemId, Name = "Test movie" };
            var library = new Mock<ILibraryManager>();
            library.Setup(manager => manager.GetItemById(ItemId)).Returns(item);
            library.Setup(manager => manager.GetLibraryOptions(item)).Returns(new LibraryOptions());
            var trickplay = new Mock<ITrickplayManager>();
            trickplay.Setup(manager => manager.GetTrickplayResolutions(ItemId)).ReturnsAsync(new Dictionary<int, TrickplayInfo>
            {
                [320] = new() { ThumbnailCount = thumbnailCount, TileWidth = tileWidth, TileHeight = tileHeight }
            });
            trickplay.Setup(manager => manager.GetTrickplayDirectory(item, tileWidth, tileHeight, 320, false)).Returns(Directory);
            Service = new TrickplayIntegrityService(library.Object, trickplay.Object, NullLogger<TrickplayIntegrityService>.Instance);
        }

        public Guid ItemId { get; } = Guid.NewGuid();

        public string Directory { get; } = Path.Combine(Path.GetTempPath(), "trickplay-integrity-tests", Guid.NewGuid().ToString("N"));

        public TrickplayIntegrityService Service { get; }

        public void Dispose() => System.IO.Directory.Delete(Directory, recursive: true);
    }
}
