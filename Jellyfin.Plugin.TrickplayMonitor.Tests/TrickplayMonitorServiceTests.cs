using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Plugin.TrickplayMonitor.Configuration;
using Jellyfin.Plugin.TrickplayMonitor.Services;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Trickplay;
using MediaBrowser.Model.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace Jellyfin.Plugin.TrickplayMonitor.Tests;

public sealed class TrickplayMonitorServiceTests
{
    [Fact]
    public async Task DashboardRequestsOnlyReadTheSharedSnapshot()
    {
        using var fixture = new Fixture();
        var initial = await fixture.Monitor.GetStatusAsync(CancellationToken.None);
        Assert.False(initial.Available);
        Assert.Equal(0, fixture.Inspections);

        fixture.StartJob(320);
        await fixture.Monitor.ObserveAsync(CancellationToken.None);
        var first = await fixture.Monitor.GetStatusAsync(CancellationToken.None);
        first.ItemName = "Client mutation";
        var second = await fixture.Monitor.GetStatusAsync(CancellationToken.None);

        Assert.Equal("Test movie", second.ItemName);
        Assert.Equal(1, fixture.Inspections);
    }

    [Fact]
    public async Task GenerationIsRecordedWithoutAnyDashboardRequests()
    {
        using var fixture = new Fixture();
        fixture.StartJob(320);
        await fixture.ObserveAsync();
        Assert.Single(fixture.Configuration.InFlight);
        fixture.SaveOutput(320);
        fixture.ActiveJob = null;
        Assert.Equal("Finalizing", (await fixture.ObserveAsync(3)).Stage);
        Assert.Equal("Completed", (await fixture.ObserveAsync(6)).Stage);

        var outcome = Assert.Single(fixture.Configuration.History);
        Assert.Equal("Completed", outcome.Result);
        Assert.Empty(fixture.Configuration.InFlight);
    }

    [Fact]
    public async Task AllWidthsMustBeSavedAndTransitionsKeepOneHistoryEntry()
    {
        using var fixture = new Fixture(320, 640);
        fixture.StartJob(320);
        await fixture.ObserveAsync();
        fixture.SaveOutput(320);
        fixture.ActiveJob = null;
        Assert.Equal("Finalizing", (await fixture.ObserveAsync(8)).Stage);
        Assert.Empty(fixture.Configuration.History);

        fixture.StartJob(640);
        var extracting = await fixture.ObserveAsync();
        Assert.Equal([320], extracting.ConfirmedWidths);
        fixture.SaveOutput(640);
        fixture.ActiveJob = null;
        await fixture.ObserveAsync(3);
        Assert.Equal("Completed", (await fixture.ObserveAsync(6)).Stage);
        Assert.Equal([320, 640], Assert.Single(fixture.Configuration.History).Widths);
    }

    [Fact]
    public async Task ReplacementRequiresChangedOutputEvenWhenMetadataIsIdentical()
    {
        using var fixture = new Fixture();
        fixture.SaveOutput(320);
        fixture.StartJob(320);
        await fixture.ObserveAsync();
        fixture.SaveOutput(320, changed: true);
        fixture.ActiveJob = null;
        await fixture.ObserveAsync(3);

        Assert.Equal("Completed", (await fixture.ObserveAsync(6)).Stage);
    }

    [Fact]
    public async Task OldMetadataDoesNotMakeAnInterruptedReplacementSuccessful()
    {
        using var fixture = new Fixture();
        fixture.SaveOutput(320);
        fixture.StartJob(320);
        await fixture.ObserveAsync();
        fixture.ActiveJob = null;
        await fixture.ObserveAsync(3);

        Assert.Equal("Unknown", (await fixture.ObserveAsync(91)).Stage);
        Assert.Equal("Unknown", Assert.Single(fixture.Configuration.History).Result);
    }

    [Fact]
    public async Task ReplacementDoesNotCompleteWhileAnotherRequiredWidthIsUnchanged()
    {
        using var fixture = new Fixture(320, 640);
        fixture.SaveOutput(320);
        fixture.SaveOutput(640);
        fixture.StartJob(320);
        await fixture.ObserveAsync();
        fixture.SaveOutput(320, changed: true);
        fixture.ActiveJob = null;
        await fixture.ObserveAsync(3);

        Assert.Equal("Finalizing", (await fixture.ObserveAsync(6)).Stage);
        Assert.Empty(fixture.Configuration.History);
    }

    [Fact]
    public async Task LateMetadataForPreviousItemIsReconciledDuringNextExtraction()
    {
        using var fixture = new Fixture();
        var firstItem = fixture.Item;
        fixture.StartJob(320);
        await fixture.ObserveAsync();
        fixture.Item = new Folder { Id = Guid.NewGuid(), Name = "Second movie" };
        fixture.StartJob(320);
        await fixture.ObserveAsync(1);
        fixture.SaveOutput(320, itemId: firstItem.Id);
        await fixture.ObserveAsync(6);

        var outcome = Assert.Single(fixture.Configuration.History);
        Assert.Equal(firstItem.Id, outcome.ItemId);
        Assert.Equal("Completed", outcome.Result);
        Assert.Single(fixture.Configuration.InFlight);
    }

    [Fact]
    public async Task ImportedMetadataWithoutObservedExtractionCreatesNoHistory()
    {
        using var fixture = new Fixture();
        fixture.SaveOutput(320);

        Assert.Equal("Idle", (await fixture.ObserveAsync()).Stage);
        Assert.Empty(fixture.Configuration.History);
    }

    [Fact]
    public async Task UnresolvedInputDoesNotExposeItsFilename()
    {
        using var fixture = new Fixture();
        fixture.StartJob(320);
        fixture.Item = null!;

        var status = await fixture.ObserveAsync();

        Assert.Equal("Unresolved library item", status.ItemName);
        Assert.DoesNotContain("input.mkv", status.ItemName, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RepeatedSameWidthDoesNotReuseEvidenceFromAnEarlierProcess()
    {
        using var fixture = new Fixture();
        fixture.SaveOutput(320);
        fixture.StartJob(320);
        await fixture.ObserveAsync();
        fixture.SaveOutput(320, changed: true);
        fixture.StartJob(320);
        await fixture.ObserveAsync(1);
        fixture.ActiveJob = null;
        await fixture.ObserveAsync(3);

        Assert.Equal("Unknown", (await fixture.ObserveAsync(91)).Stage);
    }

    [Fact]
    public async Task KeyFrameOnlyExtractionEstimatesFramesProgressAndEta()
    {
        using var fixture = new Fixture();
        fixture.StartJob(320, keyFrameOnly: true);
        fixture.WriteGeneratedFrames(10);
        var initial = await fixture.ObserveAsync();
        Assert.Equal(60, initial.ExpectedFrames);
        Assert.Equal(10, initial.GeneratedFrames);
        Assert.NotNull(initial.ProgressPercent);
        Assert.InRange(initial.ProgressPercent.Value, 16.6D, 16.7D);
        Assert.Contains("Keyframe-only extraction is active", initial.Diagnostic, StringComparison.Ordinal);

        fixture.WriteGeneratedFrames(30);
        var active = await fixture.ObserveAsync(10);
        Assert.Equal(60, active.ExpectedFrames);
        Assert.Equal(30, active.GeneratedFrames);
        Assert.Equal(50D, active.ProgressPercent);
        Assert.Equal(2D, active.ImagesPerSecond);
        Assert.Equal(15D, active.EtaSeconds);

        fixture.SaveOutput(320, thumbnailCount: 59);
        fixture.ActiveJob = null;
        var finalizing = await fixture.ObserveAsync(3);
        Assert.Equal("Finalizing", finalizing.Stage);
        Assert.DoesNotContain("Keyframe-only extraction is active", finalizing.Diagnostic ?? string.Empty, StringComparison.Ordinal);

        var completed = await fixture.ObserveAsync(6);
        Assert.Equal("Completed", completed.Stage);
        Assert.Equal(59, completed.GeneratedFrames);
        Assert.Equal(59, completed.ExpectedFrames);
        Assert.Equal(100D, completed.ProgressPercent);
        Assert.DoesNotContain("Keyframe-only extraction is active", completed.Diagnostic ?? string.Empty, StringComparison.Ordinal);
        var outcome = Assert.Single(fixture.Configuration.History);
        Assert.DoesNotContain("Keyframe-only extraction is active", outcome.Diagnostic ?? string.Empty, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HostedWorkerObservesWithoutRequestsAndStopsCleanly()
    {
        using var fixture = new Fixture();
        var applicationHost = new Mock<IServerApplicationHost>();
        applicationHost.SetupGet(host => host.ApplicationVersion).Returns(new Version(12, 0, 0));
        var observed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.OnInspection = () => observed.TrySetResult();
        using var worker = new TrickplayMonitorWorker(fixture.Monitor, fixture.History, applicationHost.Object);

        await worker.StartAsync(CancellationToken.None);
        await observed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await worker.StopAsync(CancellationToken.None);
        Assert.True(worker.ExecuteTask!.IsCompletedSuccessfully);
        Assert.Equal(1, fixture.Inspections);
    }

    [Fact]
    public async Task UnsupportedMajorDoesNotStartProcessObservation()
    {
        using var fixture = new Fixture();
        var applicationHost = new Mock<IServerApplicationHost>();
        applicationHost.SetupGet(host => host.ApplicationVersion).Returns(new Version(13, 0, 0));
        using var worker = new TrickplayMonitorWorker(fixture.Monitor, fixture.History, applicationHost.Object);
        await worker.StartAsync(CancellationToken.None);
        await worker.ExecuteTask!.ConfigureAwait(true);

        Assert.Equal(0, fixture.Inspections);
        Assert.False((await fixture.Monitor.GetStatusAsync(CancellationToken.None)).Available);
    }

    private sealed class Fixture : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "trickplay-monitor-tests", Guid.NewGuid().ToString("N"));
        private readonly Dictionary<Guid, Dictionary<int, TrickplayInfo>> _metadata = [];
        private readonly Dictionary<Guid, BaseItem> _items = [];
        private readonly ManualTimeProvider _time = new();
        private int _jobId;

        public Fixture(params int[] widths)
        {
            Directory.CreateDirectory(_root);
            Item = new Folder { Id = Guid.NewGuid(), Name = "Test movie", RunTimeTicks = TimeSpan.FromMinutes(10).Ticks };
            var library = new Mock<ILibraryManager>();
            library.Setup(manager => manager.FindByPath(It.IsAny<string>(), false)).Returns(() => Item);
            library.Setup(manager => manager.GetItemById(It.IsAny<Guid>())).Returns((Guid id) => _items.GetValueOrDefault(id));
            library.Setup(manager => manager.GetLibraryOptions(It.IsAny<BaseItem>())).Returns(new LibraryOptions());
            var configurationManager = new Mock<IServerConfigurationManager>();
            configurationManager.SetupGet(manager => manager.Configuration).Returns(new ServerConfiguration
            {
                TrickplayOptions = new TrickplayOptions { WidthResolutions = widths.Length == 0 ? [320] : widths }
            });
            var trickplay = new Mock<ITrickplayManager>();
            trickplay.Setup(manager => manager.GetTrickplayResolutions(It.IsAny<Guid>()))
                .Returns((Guid id) => Task.FromResult(_metadata.GetValueOrDefault(id) ?? []));
            trickplay.Setup(manager => manager.GetTrickplayTilePathAsync(It.IsAny<BaseItem>(), It.IsAny<int>(), 0, false))
                .Returns((BaseItem item, int width, int index, bool saveWithMedia) => Task.FromResult(TilePath(item.Id, width)));
            History = new TrickplayHistoryService(NullLogger<TrickplayHistoryService>.Instance, () => Configuration, _ => { });
            Monitor = new TrickplayMonitorService(
                library.Object,
                Mock.Of<IApplicationPaths>(),
                configurationManager.Object,
                trickplay.Object,
                History,
                NullLogger<TrickplayMonitorService>.Instance,
                _time,
                () =>
                {
                    Inspections++;
                    OnInspection?.Invoke();
                    return ActiveJob;
                });
        }

        public PluginConfiguration Configuration { get; } = new();

        public BaseItem Item { get; set; }

        public TrickplayMonitorService Monitor { get; }

        public TrickplayHistoryService History { get; }

        public TrickplayProcessInfo? ActiveJob { get; set; }

        public int Inspections { get; private set; }

        public Action? OnInspection { get; set; }

        public void StartJob(int width, bool keyFrameOnly = false)
        {
            _items[Item.Id] = Item;
            var output = Path.Combine(_root, "job" + ++_jobId, "%08d.jpg");
            Assert.True(OutputFileMatcher.TryCreate(output, out var matcher));
            ActiveJob = new TrickplayProcessInfo(int.MaxValue, (ulong)_jobId, "input.mkv", output, Path.GetDirectoryName(output)!, matcher!, 0.1D, width, keyFrameOnly);
        }

        public void WriteGeneratedFrames(int count)
        {
            Assert.NotNull(ActiveJob);
            Directory.CreateDirectory(ActiveJob.OutputDirectory);
            for (var i = 1; i <= count; i++)
            {
                var framePath = Path.Combine(ActiveJob.OutputDirectory, i.ToString("D8", System.Globalization.CultureInfo.InvariantCulture) + ".jpg");
                if (!File.Exists(framePath))
                {
                    File.WriteAllBytes(framePath, [1]);
                }
            }
        }

        public void SaveOutput(int width, bool changed = false, Guid? itemId = null, int thumbnailCount = 60)
        {
            var id = itemId ?? Item.Id;
            _items.TryAdd(id, Item);
            if (!_metadata.TryGetValue(id, out var entries))
            {
                entries = [];
                _metadata[id] = entries;
            }

            entries[width] = new TrickplayInfo { ItemId = id, Width = width, ThumbnailCount = thumbnailCount, TileWidth = 10, TileHeight = 10, Interval = 10000 };
            File.WriteAllBytes(TilePath(id, width), changed ? [1, 2, 3] : [1]);
        }

        public Task<Models.TrickplayStatus> ObserveAsync(int advanceSeconds = 0)
        {
            _time.Advance(TimeSpan.FromSeconds(advanceSeconds));
            return Monitor.ObserveAsync(CancellationToken.None);
        }

        public void Dispose()
        {
            Monitor.Dispose();
            Directory.Delete(_root, recursive: true);
        }

        private string TilePath(Guid itemId, int width) => Path.Combine(_root, itemId + "-" + width + ".jpg");
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
        private long _timestamp;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => _timestamp;

        public override DateTimeOffset GetUtcNow() => new DateTimeOffset(2026, 10, 16, 0, 0, 0, TimeSpan.Zero).AddTicks(_timestamp);

        public void Advance(TimeSpan duration) => _timestamp += duration.Ticks;
    }
}
