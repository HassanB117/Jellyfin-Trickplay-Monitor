using Jellyfin.Plugin.TrickplayMonitor.Models;
using Jellyfin.Plugin.TrickplayMonitor.Services;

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
}
