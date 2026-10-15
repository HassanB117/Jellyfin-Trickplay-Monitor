using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json.Serialization;
using System.Xml.Serialization;

namespace Jellyfin.Plugin.TrickplayMonitor.Models;

/// <summary>
/// Bounded record of an observed Trickplay generation outcome.
/// </summary>
public sealed class TrickplayHistoryEntry
{
    /// <summary>
    /// Gets or sets the identity of this observed run.
    /// </summary>
    public Guid ObservationId { get; set; }

    /// <summary>
    /// Gets or sets the Jellyfin item id.
    /// </summary>
    public Guid? ItemId { get; set; }

    /// <summary>
    /// Gets or sets the item display name.
    /// </summary>
    public string ItemName { get; set; } = "Unknown item";

    /// <summary>
    /// Gets or sets the production year.
    /// </summary>
    public int? ProductionYear { get; set; }

    /// <summary>
    /// Gets or sets the approximate generation start time.
    /// </summary>
    [XmlIgnore]
    public DateTimeOffset StartedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the time the outcome was observed.
    /// </summary>
    [XmlIgnore]
    public DateTimeOffset FinishedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the XML representation of the start time.
    /// </summary>
    [JsonIgnore]
    [XmlElement("StartedAtUtc")]
    public string SerializedStartedAtUtc
    {
        get => StartedAtUtc.ToString("O", CultureInfo.InvariantCulture);
        set => StartedAtUtc = ParseTimestamp(value);
    }

    /// <summary>
    /// Gets or sets the XML representation of the finish time.
    /// </summary>
    [JsonIgnore]
    [XmlElement("FinishedAtUtc")]
    public string SerializedFinishedAtUtc
    {
        get => FinishedAtUtc.ToString("O", CultureInfo.InvariantCulture);
        set => FinishedAtUtc = ParseTimestamp(value);
    }

    /// <summary>
    /// Gets or sets the observed generation duration in seconds.
    /// </summary>
    public double DurationSeconds { get; set; }

    /// <summary>
    /// Gets or sets the outcome: Completed or Unknown.
    /// </summary>
    public string Result { get; set; } = "Unknown";

    /// <summary>
    /// Gets or sets widths observed extracting during this run.
    /// </summary>
    [SuppressMessage("Performance", "CA1819", Justification = "A concrete collection is required for plugin configuration serialization.")]
    public int[] Widths { get; set; } = [];

    /// <summary>
    /// Gets or sets a concise outcome diagnostic.
    /// </summary>
    public string? Diagnostic { get; set; }

    private static DateTimeOffset ParseTimestamp(string value)
        => DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var timestamp)
            ? timestamp
            : default;
}
