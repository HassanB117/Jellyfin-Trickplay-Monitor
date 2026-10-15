using Jellyfin.Plugin.TrickplayMonitor.Models;
using Jellyfin.Plugin.TrickplayMonitor.Services;
using Jellyfin.Plugin.TrickplayMonitor.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace Jellyfin.Plugin.TrickplayMonitor.Tests;

public sealed class TrickplayHistoryServiceTests
{
    [Fact]
    public void AddBoundedKeepsNewestTwentyFiveEntries()
    {
        var existing = Enumerable.Range(0, 30)
            .Select(index => new TrickplayHistoryEntry { ItemName = "Item " + index })
            .ToArray();
        var newest = new TrickplayHistoryEntry { ItemName = "Newest", Widths = [320] };

        var result = TrickplayHistoryService.AddBounded(existing, newest);

        Assert.Equal(25, result.Length);
        Assert.Equal("Newest", result[0].ItemName);
        Assert.Equal("Item 23", result[^1].ItemName);
    }

    [Fact]
    public void AddBoundedClonesMutableWidths()
    {
        var newest = new TrickplayHistoryEntry { Widths = [320] };

        var result = TrickplayHistoryService.AddBounded([], newest);
        newest.Widths[0] = 640;

        Assert.Equal(320, result[0].Widths[0]);
    }

    [Fact]
    public void RestartRecoversCheckpointsOnceWithoutClaimingCompletion()
    {
        var configuration = new PluginConfiguration();
        var saves = 0;
        var history = new TrickplayHistoryService(NullLogger<TrickplayHistoryService>.Instance, () => configuration, _ => saves++);
        var entry = new TrickplayHistoryEntry
        {
            ObservationId = Guid.NewGuid(),
            ItemName = "Interrupted movie",
            StartedAtUtc = DateTimeOffset.UtcNow,
            Widths = [320]
        };
        history.Checkpoint(entry);
        history.Checkpoint(entry);
        Assert.Single(configuration.InFlight);

        history.RecoverInterruptedObservations();
        history.RecoverInterruptedObservations();

        var recovered = Assert.Single(history.GetHistory());
        Assert.Equal("Unknown", recovered.Result);
        Assert.Contains("restart", recovered.Diagnostic, StringComparison.Ordinal);
        Assert.Empty(configuration.InFlight);
        Assert.Equal(3, saves);
    }

    [Fact]
    public void CompletionRemovesCheckpointAndDoesNotDuplicateTheRun()
    {
        var configuration = new PluginConfiguration();
        var history = new TrickplayHistoryService(NullLogger<TrickplayHistoryService>.Instance, () => configuration, _ => { });
        var entry = new TrickplayHistoryEntry { ObservationId = Guid.NewGuid(), Result = "Completed" };
        history.Checkpoint(entry);
        history.Record(entry);
        history.Record(entry);
        history.RecoverInterruptedObservations();

        Assert.Equal("Completed", Assert.Single(history.GetHistory()).Result);
        Assert.Empty(configuration.InFlight);
    }
}
