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
    private const int MaximumTilesPerItem = 10000;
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
            var remainingTiles = MaximumTilesPerItem;
            foreach (var pair in metadata.OrderBy(pair => pair.Key))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var info = pair.Value;
                var expectedTiles = GetExpectedTileCount(
                    info.ThumbnailCount,
                    info.TileWidth,
                    info.TileHeight);
                var existingTiles = 0;
                var missingTiles = 0;
                var emptyTiles = 0;
                var checkedTiles = Math.Min(expectedTiles, remainingTiles);
                remainingTiles -= checkedTiles;
                var complete = expectedTiles > 0 && checkedTiles == expectedTiles;
                var diagnostic = expectedTiles <= 0
                    ? "Metadata does not describe a valid tile layout; the check is incomplete."
                    : (!complete ? "The per-item tile-check limit was reached; unchecked files have an unknown state." : null);
                if (checkedTiles > 0)
                {
                    var directory = _trickplayManager.GetTrickplayDirectory(
                        item,
                        info.TileWidth,
                        info.TileHeight,
                        pair.Key,
                        saveWithMedia);
                    for (var index = 0; index < checkedTiles; index++)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var tile = new FileInfo(
                            Path.Combine(
                                directory,
                                index.ToString(CultureInfo.InvariantCulture) + ".jpg"));
                        try
                        {
                            _ = File.GetAttributes(tile.FullName);
                            if (tile.Length == 0)
                            {
                                emptyTiles++;
                            }
                            else
                            {
                                existingTiles++;
                            }
                        }
                        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
                        {
                            missingTiles++;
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
                        CheckedTiles = checkedTiles,
                        MissingTiles = missingTiles,
                        EmptyTiles = emptyTiles,
                        CheckComplete = complete,
                        Healthy = complete && existingTiles == expectedTiles,
                        Diagnostic = diagnostic
                    });
            }

            return new TrickplayIntegrityReport
            {
                Available = true,
                ItemId = itemId,
                ItemName = item.Name,
                Status = results.Any(result => result.MissingTiles > 0 || result.EmptyTiles > 0)
                    ? "Issues"
                    : (results.All(result => result.Healthy) ? "FilesPresent" : "Incomplete"),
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
