using System.Diagnostics.CodeAnalysis;
using Jellyfin.Plugin.TrickplayMonitor.Models;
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

    /// <summary>
    /// Initializes a new instance of the <see cref="TrickplayHistoryService"/> class.
    /// </summary>
    public TrickplayHistoryService(ILogger<TrickplayHistoryService> logger)
    {
        _logger = logger;
    }

    /// <summary>
    /// Gets a newest-first history snapshot.
    /// </summary>
    public IReadOnlyList<TrickplayHistoryEntry> GetHistory()
    {
        lock (_sync)
        {
            return Plugin.Instance?.Configuration.History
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
            var plugin = Plugin.Instance;
            if (plugin is null)
            {
                return;
            }

            try
            {
                plugin.Configuration.History = AddBounded(plugin.Configuration.History, entry);
                plugin.SaveConfiguration(plugin.Configuration);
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
        return [Clone(entry), .. existing.Take(MaximumEntries - 1).Select(Clone)];
    }

    private static TrickplayHistoryEntry Clone(TrickplayHistoryEntry entry)
        => new()
        {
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
