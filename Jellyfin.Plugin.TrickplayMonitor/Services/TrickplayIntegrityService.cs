using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Jellyfin.Plugin.TrickplayMonitor.Models;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Trickplay;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.TrickplayMonitor.Services;

/// <summary>
/// Performs an on-demand, read-only tile integrity check for one item.
/// </summary>
public sealed partial class TrickplayIntegrityService
{
    private const int MaximumTilesPerResolution = 10000;
    private readonly ILibraryManager _libraryManager;
    private readonly ILogger<TrickplayIntegrityService> _logger;
    private readonly ITrickplayManager _trickplayManager;

    /// <summary>
    /// Initializes a new instance of the <see cref="TrickplayIntegrityService"/> class.
    /// </summary>
    public TrickplayIntegrityService(
        ILibraryManager libraryManager,
        ITrickplayManager trickplayManager,
        ILogger<TrickplayIntegrityService> logger)
    {
        _libraryManager = libraryManager;
        _trickplayManager = trickplayManager;
        _logger = logger;
    }

    /// <summary>
    /// Checks that each metadata-implied tile exists and is non-empty.
    /// </summary>
    [SuppressMessage("Design", "CA1031", Justification = "The diagnostic endpoint reports filesystem and Jellyfin API failures as unavailable.")]
    [SuppressMessage(
        "Security",
        "CA3003",
        Justification = "The path is produced by Jellyfin's ITrickplayManager for an existing library item; the route supplies only a parsed Guid.")]
    public async Task<TrickplayIntegrityReport> CheckAsync(Guid itemId, CancellationToken cancellationToken)
    {
        try
        {
            var item = _libraryManager.GetItemById(itemId);
            if (item is null)
            {
                return new TrickplayIntegrityReport
                {
                    Available = true,
                    ItemId = itemId,
                    Status = "NotFound",
                    Diagnostic = "The library item no longer exists."
                };
            }

            var metadata = await _trickplayManager.GetTrickplayResolutions(itemId).ConfigureAwait(false);
            if (metadata.Count == 0)
            {
                return new TrickplayIntegrityReport
                {
                    Available = true,
                    ItemId = itemId,
                    ItemName = item.Name,
                    Status = "NoData",
                    Diagnostic = "No saved Trickplay metadata exists for this item."
                };
            }

            var saveWithMedia = _libraryManager.GetLibraryOptions(item).SaveTrickplayWithMedia;
            var results = new List<TrickplayIntegrityResolution>(metadata.Count);
            foreach (var pair in metadata.OrderBy(pair => pair.Key))
            {
                var info = pair.Value;
                var expectedTiles = GetExpectedTileCount(
                    info.ThumbnailCount,
                    info.TileWidth,
                    info.TileHeight);
                var existingTiles = 0;
                var diagnostic = expectedTiles > MaximumTilesPerResolution
                    ? "Metadata implies too many tiles to check safely."
                    : null;
                if (expectedTiles is > 0 and <= MaximumTilesPerResolution)
                {
                    var directory = _trickplayManager.GetTrickplayDirectory(
                        item,
                        info.TileWidth,
                        info.TileHeight,
                        pair.Key,
                        saveWithMedia);
                    for (var index = 0; index < expectedTiles; index++)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var tile = new FileInfo(
                            Path.Combine(
                                directory,
                                index.ToString(CultureInfo.InvariantCulture) + ".jpg"));
                        if (tile.Exists && tile.Length > 0)
                        {
                            existingTiles++;
                        }
                    }
                }

                results.Add(
                    new TrickplayIntegrityResolution
                    {
                        Width = pair.Key,
                        ThumbnailCount = info.ThumbnailCount,
                        ExpectedTiles = expectedTiles,
                        ExistingTiles = existingTiles,
                        Healthy = expectedTiles is > 0 and <= MaximumTilesPerResolution
                            && existingTiles == expectedTiles,
                        Diagnostic = diagnostic
                    });
            }

            return new TrickplayIntegrityReport
            {
                Available = true,
                ItemId = itemId,
                ItemName = item.Name,
                Status = results.All(result => result.Healthy) ? "Healthy" : "Issues",
                Resolutions = results
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogIntegrityFailure(_logger, itemId, ex);
            return new TrickplayIntegrityReport
            {
                ItemId = itemId,
                Status = "Unavailable",
                Diagnostic = "The integrity check could not read Trickplay metadata or tile files."
            };
        }
    }

    internal static int GetExpectedTileCount(int thumbnailCount, int tileWidth, int tileHeight)
    {
        var thumbnailsPerTile = (long)tileWidth * tileHeight;
        return thumbnailsPerTile > 0 && thumbnailCount > 0
            ? (int)Math.Ceiling(thumbnailCount / (double)thumbnailsPerTile)
            : 0;
    }

    [LoggerMessage(EventId = 21, Level = LogLevel.Warning, Message = "Unable to check Trickplay integrity for item {ItemId}.")]
    private static partial void LogIntegrityFailure(ILogger logger, Guid itemId, Exception exception);
}
