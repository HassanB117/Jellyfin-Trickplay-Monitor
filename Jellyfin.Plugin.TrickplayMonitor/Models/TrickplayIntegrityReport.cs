namespace Jellyfin.Plugin.TrickplayMonitor.Models;

/// <summary>
/// Read-only integrity result for one library item.
/// </summary>
public sealed class TrickplayIntegrityReport
{
    /// <summary>
    /// Gets or sets a value indicating whether the check could run.
    /// </summary>
    public bool Available { get; set; }

    /// <summary>
    /// Gets or sets the checked item id.
    /// </summary>
    public Guid ItemId { get; set; }

    /// <summary>
    /// Gets or sets the item display name.
    /// </summary>
    public string? ItemName { get; set; }

    /// <summary>
    /// Gets or sets the result: FilesPresent, Issues, Incomplete, NoData, NotFound, or Unavailable.
    /// </summary>
    public string Status { get; set; } = "Unavailable";

    /// <summary>
    /// Gets or sets per-resolution results.
    /// </summary>
    public IReadOnlyList<TrickplayIntegrityResolution> Resolutions { get; set; } = [];

    /// <summary>
    /// Gets or sets a concise diagnostic.
    /// </summary>
    public string? Diagnostic { get; set; }
}

/// <summary>
/// Integrity result for one stored Trickplay width.
/// </summary>
public sealed class TrickplayIntegrityResolution
{
    /// <summary>
    /// Gets or sets the thumbnail width.
    /// </summary>
    public int Width { get; set; }

    /// <summary>
    /// Gets or sets the metadata thumbnail count.
    /// </summary>
    public int ThumbnailCount { get; set; }

    /// <summary>
    /// Gets or sets the tile count implied by metadata.
    /// </summary>
    public int ExpectedTiles { get; set; }

    /// <summary>
    /// Gets or sets the number of expected, non-empty tile files found.
    /// </summary>
    public int ExistingTiles { get; set; }

    /// <summary>
    /// Gets or sets the number of tile files inspected.
    /// </summary>
    public int CheckedTiles { get; set; }

    /// <summary>
    /// Gets or sets the number of inspected tiles that are missing.
    /// </summary>
    public int MissingTiles { get; set; }

    /// <summary>
    /// Gets or sets the number of inspected tiles that are empty.
    /// </summary>
    public int EmptyTiles { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether every expected tile was inspected.
    /// </summary>
    public bool CheckComplete { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether all expected tiles exist and are non-empty. This does not verify image decoding.
    /// </summary>
    public bool Healthy { get; set; }

    /// <summary>
    /// Gets or sets a concise per-resolution diagnostic.
    /// </summary>
    public string? Diagnostic { get; set; }
}
