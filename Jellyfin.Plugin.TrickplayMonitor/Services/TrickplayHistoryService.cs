using System.Diagnostics.CodeAnalysis;
using Jellyfin.Plugin.TrickplayMonitor.Models;
using Jellyfin.Plugin.TrickplayMonitor.Configuration;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.TrickplayMonitor.Services;

/// <summary>
/// Stores a small, persistent history in the plugin configuration.
/// </summary>
public sealed partial class TrickplayHistoryService
{
    private const int MaximumEntries = 25;
    private readonly ILogger<TrickplayHistoryService> _logger;
    private readonly object _sync = new();
    private readonly Func<PluginConfiguration?> _getConfiguration;
    private readonly Action<PluginConfiguration> _saveConfiguration;

    /// <summary>
    /// Initializes a new instance of the <see cref="TrickplayHistoryService"/> class.
    /// </summary>
    public TrickplayHistoryService(ILogger<TrickplayHistoryService> logger)
        : this(logger, () => Plugin.Instance?.Configuration, configuration => Plugin.Instance?.SaveConfiguration(configuration))
    {
    }

    internal TrickplayHistoryService(
        ILogger<TrickplayHistoryService> logger,
        Func<PluginConfiguration?> getConfiguration,
        Action<PluginConfiguration> saveConfiguration)
    {
        _logger = logger;
        _getConfiguration = getConfiguration;
        _saveConfiguration = saveConfiguration;
    }

    /// <summary>
    /// Gets a newest-first history snapshot.
    /// </summary>
    public IReadOnlyList<TrickplayHistoryEntry> GetHistory()
    {
        lock (_sync)
        {
            return _getConfiguration()?.History
                .Select(Clone)
                .ToArray()
                ?? [];
        }
    }

    /// <summary>
    /// Records one terminal observed outcome.
    /// </summary>
    [SuppressMessage("Design", "CA1031", Justification = "History persistence must not make live monitoring fail.")]
    public void Record(TrickplayHistoryEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        lock (_sync)
        {
            var configuration = _getConfiguration();
            if (configuration is null)
            {
                return;
            }

            try
            {
                configuration.History = AddBounded(configuration.History, entry);
                configuration.InFlight = configuration.InFlight.Where(candidate => candidate.ObservationId != entry.ObservationId).ToArray();
                _saveConfiguration(configuration);
            }
            catch (Exception ex)
            {
                LogHistorySaveFailure(_logger, ex);
            }
        }
    }

    /// <summary>
    /// Saves a bounded in-flight checkpoint without writing on every sample.
    /// </summary>
    public void Checkpoint(TrickplayHistoryEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        UpdateConfiguration(configuration =>
            configuration.InFlight = [Clone(entry), .. configuration.InFlight.Where(candidate => candidate.ObservationId != entry.ObservationId).Take(MaximumEntries - 1)]);
    }

    /// <summary>
    /// Converts previous in-flight checkpoints into unknown outcomes after restart.
    /// </summary>
    public void RecoverInterruptedObservations()
    {
        UpdateConfiguration(configuration =>
        {
            foreach (var entry in configuration.InFlight.Reverse())
            {
                entry.Result = "Unknown";
                entry.Diagnostic = "Observation was interrupted by a server restart; the generation outcome is unknown. Finish time is the last checkpoint.";
                configuration.History = AddBounded(configuration.History, entry);
            }

            configuration.InFlight = [];
        }, onlyWhenInFlight: true);
    }

    [SuppressMessage("Design", "CA1031", Justification = "Checkpoint persistence must not stop background monitoring.")]
    private void UpdateConfiguration(Action<PluginConfiguration> update, bool onlyWhenInFlight = false)
    {
        lock (_sync)
        {
            var configuration = _getConfiguration();
            if (configuration is null || (onlyWhenInFlight && configuration.InFlight.Length == 0))
            {
                return;
            }

            try
            {
                update(configuration);
                _saveConfiguration(configuration);
            }
            catch (Exception ex)
            {
                LogHistorySaveFailure(_logger, ex);
            }
        }
    }

    internal static TrickplayHistoryEntry[] AddBounded(
        IEnumerable<TrickplayHistoryEntry> existing,
        TrickplayHistoryEntry entry)
    {
        ArgumentNullException.ThrowIfNull(existing);
        ArgumentNullException.ThrowIfNull(entry);
        return [Clone(entry), .. existing.Where(candidate => entry.ObservationId == Guid.Empty || candidate.ObservationId != entry.ObservationId).Take(MaximumEntries - 1).Select(Clone)];
    }

    private static TrickplayHistoryEntry Clone(TrickplayHistoryEntry entry)
        => new()
        {
            ObservationId = entry.ObservationId,
            ItemId = entry.ItemId,
            ItemName = entry.ItemName,
            ProductionYear = entry.ProductionYear,
            StartedAtUtc = entry.StartedAtUtc,
            FinishedAtUtc = entry.FinishedAtUtc,
            DurationSeconds = entry.DurationSeconds,
            Result = entry.Result,
            Widths = [.. entry.Widths],
            Diagnostic = entry.Diagnostic
        };

    [LoggerMessage(EventId = 20, Level = LogLevel.Warning, Message = "Unable to save Trickplay Monitor history.")]
    private static partial void LogHistorySaveFailure(ILogger logger, Exception exception);
}
