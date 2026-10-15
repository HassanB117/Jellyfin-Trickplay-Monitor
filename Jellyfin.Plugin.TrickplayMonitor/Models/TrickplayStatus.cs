namespace Jellyfin.Plugin.TrickplayMonitor.Models;

/// <summary>
/// Current trickplay generation status.
/// </summary>
public sealed class TrickplayStatus
{
    /// <summary>
    /// Gets or sets the observable generation stage.
    /// </summary>
    public string Stage { get; set; } = "Idle";

    /// <summary>
    /// Gets or sets a value indicating whether the monitor can inspect process state.
    /// </summary>
    public bool Available { get; set; }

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
    /// Gets or sets the actual thumbnail width currently being processed.
    /// </summary>
    public int? CurrentWidth { get; set; }

    /// <summary>
    /// Gets or sets the effective thumbnail widths expected for the current item.
    /// </summary>
    public IReadOnlyList<int> TargetWidths { get; set; } = [];

    /// <summary>
    /// Gets or sets widths confirmed in Jellyfin Trickplay metadata.
    /// </summary>
    public IReadOnlyList<int> CompletedWidths { get; set; } = [];

    /// <summary>
    /// Gets or sets observed widths whose newly saved output has been confirmed.
    /// </summary>
    public IReadOnlyList<int> ConfirmedWidths { get; set; } = [];

    /// <summary>
    /// Gets or sets the generated JPEG frame count.
    /// </summary>
    public long GeneratedFrames { get; set; }

    /// <summary>
    /// Gets or sets the estimated final JPEG frame count.
    /// </summary>
    public long? ExpectedFrames { get; set; }

    /// <summary>
    /// Gets or sets the estimated extraction progress percentage for the current width.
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
    /// Gets or sets estimated remaining extraction time for the current width in seconds.
    /// </summary>
    public double? EtaSeconds { get; set; }

    /// <summary>
    /// Gets or sets a non-fatal diagnostic message.
    /// </summary>
    public string? Diagnostic { get; set; }
}
