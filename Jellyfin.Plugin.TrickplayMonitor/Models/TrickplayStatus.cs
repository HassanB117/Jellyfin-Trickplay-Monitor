namespace Jellyfin.Plugin.TrickplayMonitor.Models;

/// <summary>
/// Current trickplay generation status.
/// </summary>
public sealed class TrickplayStatus
{
    /// <summary>
    /// Gets or sets a value indicating whether a trickplay FFmpeg job is active.
    /// </summary>
    public bool Active { get; set; }

    /// <summary>
    /// Gets or sets the Jellyfin item id, when the input path resolves to a library item.
    /// </summary>
    public Guid? ItemId { get; set; }

    /// <summary>
    /// Gets or sets the Jellyfin item display name.
    /// </summary>
    public string? ItemName { get; set; }

    /// <summary>
    /// Gets or sets the production year, when available.
    /// </summary>
    public int? ProductionYear { get; set; }

    /// <summary>
    /// Gets or sets the source file path.
    /// </summary>
    public string? InputPath { get; set; }

    /// <summary>
    /// Gets or sets the FFmpeg process id.
    /// </summary>
    public int? ProcessId { get; set; }

    /// <summary>
    /// Gets or sets the temporary JPEG directory.
    /// </summary>
    public string? TempDirectory { get; set; }

    /// <summary>
    /// Gets or sets the generated JPEG frame count.
    /// </summary>
    public long GeneratedFrames { get; set; }

    /// <summary>
    /// Gets or sets the estimated final JPEG frame count.
    /// </summary>
    public long? ExpectedFrames { get; set; }

    /// <summary>
    /// Gets or sets the estimated per-item progress percentage.
    /// </summary>
    public double? ProgressPercent { get; set; }

    /// <summary>
    /// Gets or sets the configured extraction interval in seconds.
    /// </summary>
    public double? ImageIntervalSeconds { get; set; }

    /// <summary>
    /// Gets or sets measured JPEG generation speed.
    /// </summary>
    public double? ImagesPerSecond { get; set; }

    /// <summary>
    /// Gets or sets elapsed FFmpeg process time in seconds.
    /// </summary>
    public double? ElapsedSeconds { get; set; }

    /// <summary>
    /// Gets or sets estimated remaining time in seconds.
    /// </summary>
    public double? EtaSeconds { get; set; }

    /// <summary>
    /// Gets or sets a non-fatal diagnostic message.
    /// </summary>
    public string? Diagnostic { get; set; }
}
