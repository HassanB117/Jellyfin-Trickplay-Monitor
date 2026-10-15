using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Enums;
using Jellyfin.Plugin.TrickplayMonitor.Models;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Trickplay;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.TrickplayMonitor.Services;

/// <summary>
/// Observes Jellyfin Trickplay extraction and confirms saved results.
/// </summary>
public sealed partial class TrickplayMonitorService : IDisposable
{
    private const int MaximumCommandLineBytes = 1024 * 1024;
    private const int SummaryMaximumRecords = 10000;
    private const int SummaryPageSize = 1000;
    private const int MaximumPendingObservations = 24;
    private const string CompletedStage = "Completed";
    private const string ExtractingStage = "Extracting";
    private const string FinalizingStage = "Finalizing";
    private const string IdleStage = "Idle";
    private const string UnknownStage = "Unknown";
    private const string UnavailableStage = "Unavailable";
    private static readonly TimeSpan CompletedDisplayDuration = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan FailureLogInterval = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan MetadataCheckInterval = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan ReconciliationTimeout = TimeSpan.FromSeconds(90);
    private static readonly TimeSpan CompletionSettleDuration = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan SummaryCacheDuration = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan SummaryFailureCacheDuration = TimeSpan.FromSeconds(30);
    private readonly IApplicationPaths _applicationPaths;
    private readonly IServerConfigurationManager _configurationManager;
    private readonly ProcessElapsedTracker _elapsedTracker;
    private readonly TrickplayHistoryService _historyService;
    private readonly ILibraryManager _libraryManager;
    private readonly ILogger<TrickplayMonitorService> _logger;
    private readonly RollingRateTracker _rateTracker;
    private readonly object _statusCacheSync = new();
    private readonly SemaphoreSlim _statusGate = new(1, 1);
    private readonly object _summaryCacheSync = new();
    private readonly SemaphoreSlim _summaryGate = new(1, 1);
    private readonly TimeProvider _timeProvider;
    private readonly ITrickplayManager _trickplayManager;
    private readonly Func<TrickplayProcessInfo?>? _findActiveJob;
    private readonly List<TrackedExtraction> _pendingExtractions = [];
    private TrickplayStatus? _cachedStatus;
    private TrickplayLibrarySummary? _cachedSummary;
    private long _cachedSummaryTimestamp;
    private bool _hasLoggedInspectionFailure;
    private bool _hasLoggedMetadataFailure;
    private long _lastFailureLogTimestamp;
    private TrackedExtraction? _trackedExtraction;

    /// <summary>
    /// Initializes a new instance of the <see cref="TrickplayMonitorService" /> class.
    /// </summary>
    /// <param name="libraryManager">Jellyfin library manager.</param>
    /// <param name="applicationPaths">Jellyfin application paths.</param>
    /// <param name="configurationManager">Jellyfin server configuration.</param>
    /// <param name="trickplayManager">Jellyfin Trickplay manager.</param>
    /// <param name="historyService">Bounded generation history.</param>
    /// <param name="logger">Logger.</param>
    public TrickplayMonitorService(
        ILibraryManager libraryManager,
        IApplicationPaths applicationPaths,
        IServerConfigurationManager configurationManager,
        ITrickplayManager trickplayManager,
        TrickplayHistoryService historyService,
        ILogger<TrickplayMonitorService> logger)
        : this(
            libraryManager,
            applicationPaths,
            configurationManager,
            trickplayManager,
            historyService,
            logger,
            TimeProvider.System)
    {
    }

    internal TrickplayMonitorService(
        ILibraryManager libraryManager,
        IApplicationPaths applicationPaths,
        IServerConfigurationManager configurationManager,
        ITrickplayManager trickplayManager,
        TrickplayHistoryService historyService,
        ILogger<TrickplayMonitorService> logger,
        TimeProvider timeProvider,
        Func<TrickplayProcessInfo?>? findActiveJob = null)
    {
        _libraryManager = libraryManager;
        _applicationPaths = applicationPaths;
        _configurationManager = configurationManager;
        _trickplayManager = trickplayManager;
        _historyService = historyService;
        _logger = logger;
        _timeProvider = timeProvider;
        _rateTracker = new RollingRateTracker(timeProvider);
        _elapsedTracker = new ProcessElapsedTracker(timeProvider);
        _findActiveJob = findActiveJob;
    }

    /// <summary>
    /// Gets the latest background observation without inspecting processes.
    /// </summary>
    /// <param name="cancellationToken">Request cancellation token.</param>
    /// <returns>Current Trickplay status.</returns>
    public Task<TrickplayStatus> GetStatusAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_statusCacheSync)
        {
            return Task.FromResult(CloneStatus(_cachedStatus ?? new TrickplayStatus
            {
                Stage = UnavailableStage,
                Diagnostic = "Background observation is starting."
            }));
        }
    }

    internal void SetUnsupportedVersion()
        => SetCachedStatus(new TrickplayStatus
        {
            Stage = UnavailableStage,
            Diagnostic = "This plugin supports Jellyfin 12.x only."
        });

    [SuppressMessage(
        "Design",
        "CA1031",
        Justification = "The monitoring endpoint must contain unexpected procfs races and report an unavailable state instead of failing the request.")]
    internal async Task<TrickplayStatus> ObserveAsync(CancellationToken cancellationToken)
    {
        await _statusGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            TrickplayStatus status;
            try
            {
                status = await BuildStatusAsync().ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                _hasLoggedInspectionFailure = false;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                var now = _timeProvider.GetTimestamp();
                if (!_hasLoggedInspectionFailure
                    || _timeProvider.GetElapsedTime(_lastFailureLogTimestamp, now) >= FailureLogInterval)
                {
                    LogStatusInspectionFailure(_logger, ex);
                    _hasLoggedInspectionFailure = true;
                    _lastFailureLogTimestamp = now;
                }

                status = new TrickplayStatus
                {
                    Stage = UnavailableStage,
                    Available = false,
                    Diagnostic = "Unable to inspect Jellyfin Trickplay process information."
                };
            }

            SetCachedStatus(status);
            return status;
        }
        finally
        {
            _statusGate.Release();
        }
    }

    /// <summary>
    /// Gets a cached, lightweight library metadata summary.
    /// </summary>
    /// <param name="cancellationToken">Request cancellation token.</param>
    /// <returns>Library summary.</returns>
    [SuppressMessage(
        "Design",
        "CA1031",
        Justification = "The summary endpoint must contain unexpected Jellyfin API failures and return an unavailable summary.")]
    public async Task<TrickplayLibrarySummary> GetLibrarySummaryAsync(CancellationToken cancellationToken)
    {
        var cached = GetCachedSummary();
        if (cached is not null)
        {
            return cached;
        }

        await _summaryGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            cached = GetCachedSummary();
            if (cached is not null)
            {
                return cached;
            }

            TrickplayLibrarySummary summary;
            try
            {
                summary = await BuildLibrarySummaryAsync().ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                LogSummaryFailure(_logger, ex);
                summary = new TrickplayLibrarySummary
                {
                    Available = false,
                    ConfiguredWidths = GetConfiguredWidths(),
                    UpdatedAtUtc = _timeProvider.GetUtcNow(),
                    Diagnostic = "Unable to read the Trickplay library summary."
                };
            }

            lock (_summaryCacheSync)
            {
                _cachedSummary = summary;
                _cachedSummaryTimestamp = _timeProvider.GetTimestamp();
            }

            return summary;
        }
        finally
        {
            _summaryGate.Release();
        }
    }

    private async Task<TrickplayStatus> BuildStatusAsync()
    {
        if (_findActiveJob is null && !OperatingSystem.IsLinux())
        {
            return new TrickplayStatus
            {
                Stage = UnavailableStage,
                Available = false,
                Diagnostic = "Process detection currently supports Linux Jellyfin servers."
            };
        }

        foreach (var pending in _pendingExtractions.ToArray())
        {
            await ReconcileAsync(pending).ConfigureAwait(false);
            if (pending.TerminalStage is not null)
            {
                _pendingExtractions.Remove(pending);
            }
        }

        var job = _findActiveJob is null ? FindActiveJob() : _findActiveJob();
        if (job is null)
        {
            _rateTracker.Cleanup(activeKey: null);
            _elapsedTracker.Cleanup(activeKey: null);
            return await BuildPostExtractionStatusAsync().ConfigureAwait(false);
        }

        var status = await BuildActiveStatusAsync(job).ConfigureAwait(false);
        _rateTracker.Cleanup(job.SampleKey);
        _elapsedTracker.Cleanup(job.SampleKey);
        return status;
    }

    private async Task<TrickplayStatus> BuildActiveStatusAsync(TrickplayProcessInfo job)
    {
        var status = new TrickplayStatus
        {
            Stage = ExtractingStage,
            Available = true,
            Active = true,
            ImageIntervalSeconds = 1D / job.FramesPerSecond
        };

        BaseItem? item = null;
        try
        {
            item = _libraryManager.FindByPath(job.InputPath, false);
            if (item is not null)
            {
                status.ItemId = item.Id;
                status.ItemName = item.Name;
                status.ProductionYear = item.ProductionYear;
                if (!job.KeyFrameOnly)
                {
                    status.ExpectedFrames = TrickplayProgressCalculator.EstimateExpectedFrames(item.RunTimeTicks, job.FramesPerSecond);
                }
            }
            else
            {
                status.ItemName = "Unresolved library item";
                status.Diagnostic = "The detected input could not be resolved to a Jellyfin library item.";
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            LogLibraryResolutionFailure(_logger, ex);
            status.ItemName = "Unresolved library item";
            status.Diagnostic = "The detected input could not be resolved to a Jellyfin library item.";
        }

        var now = _timeProvider.GetTimestamp();
        var sameExtraction = _trackedExtraction?.Key == job.SampleKey;
        var sameItem = _trackedExtraction?.TerminalStage is null
            && status.ItemId.HasValue
            && _trackedExtraction?.Snapshot.ItemId == status.ItemId;

        if (!sameExtraction)
        {
            if (_trackedExtraction is not null && !sameItem && _trackedExtraction.TerminalStage is null)
            {
                _trackedExtraction.MissingSince ??= now;
                await ReconcileAsync(_trackedExtraction).ConfigureAwait(false);
                if (_trackedExtraction.TerminalStage is null)
                {
                    if (_pendingExtractions.Count >= MaximumPendingObservations)
                    {
                        SetTerminalStage(_pendingExtractions[0], UnknownStage, now, "Observation capacity was reached before completion could be confirmed.");
                        _pendingExtractions.RemoveAt(0);
                    }

                    _pendingExtractions.Add(_trackedExtraction);
                }
            }

            var metadata = status.ItemId.HasValue
                ? await TryReadMetadataAsync(status.ItemId.Value).ConfigureAwait(false)
                : null;
            if (sameItem)
            {
                ApplyMetadata(_trackedExtraction!, metadata, includeCurrentWidth: true);
                status.TargetWidths = [.. _trackedExtraction!.Snapshot.TargetWidths];
            }
            else
            {
                status.TargetWidths = TrickplayResolutionPlanner.GetEffectiveWidths(GetConfiguredWidths(), item is null ? null : GetSourceWidth(item));
            }

            status.CurrentWidth = TrickplayResolutionPlanner.GetCurrentWidth(job.ActualWidth, status.TargetWidths, metadata?.Keys.ToHashSet() ?? []);
            if (status.CurrentWidth is > 0 && !status.TargetWidths.Contains(status.CurrentWidth.Value))
            {
                status.TargetWidths = [.. status.TargetWidths, status.CurrentWidth.Value];
            }

            if (!sameItem)
            {
                _trackedExtraction = new TrackedExtraction(
                    job.SampleKey,
                    CloneStatus(status),
                    metadata,
                    now,
                    _timeProvider.GetUtcNow() - TimeSpan.FromSeconds(_elapsedTracker.GetElapsedSeconds(job.SampleKey) ?? 0D));
            }

            _trackedExtraction!.Key = job.SampleKey;
            if (status.CurrentWidth is > 0)
            {
                if (_trackedExtraction.ObservedWidths.Contains(status.CurrentWidth.Value)
                    && _trackedExtraction.Baseline is not null
                    && metadata is not null
                    && metadata.TryGetValue(status.CurrentWidth.Value, out var previousOutput))
                {
                    _trackedExtraction.Baseline[status.CurrentWidth.Value] = previousOutput;
                }

                _trackedExtraction.ObservedWidths.Add(status.CurrentWidth.Value);
                _trackedExtraction.ConfirmedWidths.Remove(status.CurrentWidth.Value);
                _trackedExtraction.ReplacingExisting |= _trackedExtraction.Baseline?.ContainsKey(status.CurrentWidth.Value) == true;
            }

            _trackedExtraction.LastMetadataCheck = now;
        }
        else
        {
            status.TargetWidths = [.. _trackedExtraction!.Snapshot.TargetWidths];
            status.CurrentWidth = _trackedExtraction.Snapshot.CurrentWidth;
            if (_timeProvider.GetElapsedTime(_trackedExtraction.LastMetadataCheck, now) >= MetadataCheckInterval && status.ItemId.HasValue)
            {
                ApplyMetadata(_trackedExtraction, await TryReadMetadataAsync(status.ItemId.Value).ConfigureAwait(false), includeCurrentWidth: false);
                _trackedExtraction.LastMetadataCheck = now;
            }
        }

        status.CompletedWidths = [.. _trackedExtraction!.StoredWidths.Order()];
        status.ConfirmedWidths = [.. _trackedExtraction.ConfirmedWidths.Order()];
        if (_trackedExtraction.Baseline is null && status.ItemId.HasValue)
        {
            status.Diagnostic = AppendDiagnostic(status.Diagnostic, "Initial metadata could not be read; completion confirmation may be unavailable.");
        }

        if (job.KeyFrameOnly)
        {
            status.Diagnostic = AppendDiagnostic(status.Diagnostic, "Keyframe-only extraction is active; expected frames, progress, and ETA are unavailable.");
        }

        status.GeneratedFrames = CountGeneratedFrames(job);
        status.ElapsedSeconds = _elapsedTracker.GetElapsedSeconds(job.SampleKey);
        status.ImagesPerSecond = _rateTracker.AddSample(job.SampleKey, status.GeneratedFrames);
        status.ProgressPercent = TrickplayProgressCalculator.CalculateProgress(status.GeneratedFrames, status.ExpectedFrames);
        status.EtaSeconds = TrickplayProgressCalculator.CalculateEta(status.GeneratedFrames, status.ExpectedFrames, status.ImagesPerSecond);

        _trackedExtraction.Snapshot = CloneStatus(status);
        _trackedExtraction.MissingSince = null;
        if (!sameExtraction)
        {
            _historyService.Checkpoint(CreateHistoryEntry(_trackedExtraction, "Unknown", "Generation was still being observed at the last checkpoint."));
        }

        return status;
    }

    private async Task<TrickplayStatus> BuildPostExtractionStatusAsync()
    {
        if (_trackedExtraction is null)
        {
            return CreateIdleStatus();
        }

        await ReconcileAsync(_trackedExtraction).ConfigureAwait(false);
        if (_trackedExtraction.TerminalStage is not null)
        {
            if (_timeProvider.GetElapsedTime(_trackedExtraction.TerminalSince!.Value) >= CompletedDisplayDuration)
            {
                _trackedExtraction = null;
                return CreateIdleStatus();
            }

            return CreatePostExtractionStatus(_trackedExtraction, _trackedExtraction.TerminalStage);
        }

        return CreatePostExtractionStatus(_trackedExtraction, FinalizingStage);
    }

    private async Task ReconcileAsync(TrackedExtraction tracked)
    {
        if (tracked.TerminalStage is not null)
        {
            return;
        }

        var now = _timeProvider.GetTimestamp();
        tracked.MissingSince ??= now;
        if (!tracked.Snapshot.ItemId.HasValue || tracked.Snapshot.CurrentWidth is not > 0)
        {
            SetTerminalStage(tracked, UnknownStage, now, "The source item or extraction width could not be resolved.");
            return;
        }

        if (_timeProvider.GetElapsedTime(tracked.LastMetadataCheck, now) >= MetadataCheckInterval)
        {
            tracked.LastMetadataCheck = now;
            var metadata = await TryReadMetadataAsync(tracked.Snapshot.ItemId.Value).ConfigureAwait(false);
            ApplyMetadata(tracked, metadata, includeCurrentWidth: true);
            // Require a fresh metadata read, evidence for every observed extraction, and a
            // quiet interval between resolutions. Existing unchanged data cannot prove replacement.
            if (metadata is not null
                && tracked.Baseline is not null
                && tracked.Snapshot.TargetWidths.Count > 0
                && tracked.Snapshot.TargetWidths.All(metadata.ContainsKey)
                && tracked.ObservedWidths.Count > 0
                && tracked.ObservedWidths.All(tracked.ConfirmedWidths.Contains)
                && (!tracked.ReplacingExisting || tracked.Snapshot.TargetWidths.All(tracked.ConfirmedWidths.Contains))
                && _timeProvider.GetElapsedTime(tracked.MissingSince.Value, now) >= CompletionSettleDuration)
            {
                var thumbnailCount = metadata[tracked.Snapshot.CurrentWidth.Value].ThumbnailCount;
                tracked.Snapshot.GeneratedFrames = thumbnailCount;
                tracked.Snapshot.ExpectedFrames = thumbnailCount;
                tracked.Snapshot.ProgressPercent = 100D;
                SetTerminalStage(tracked, CompletedStage, now);
                InvalidateSummary();
                return;
            }
        }

        if (_timeProvider.GetElapsedTime(tracked.MissingSince.Value, now) >= ReconciliationTimeout)
        {
            SetTerminalStage(tracked, UnknownStage, now, "Newly saved output could not be confirmed for every required width before the observation timeout. The process exit reason is unavailable.");
        }
    }

    private static void ApplyMetadata(TrackedExtraction tracked, Dictionary<int, MetadataEvidence>? metadata, bool includeCurrentWidth)
    {
        if (metadata is null)
        {
            return;
        }

        tracked.StoredWidths = metadata.Keys.ToHashSet();
        foreach (var width in tracked.ObservedWidths)
        {
            if ((!includeCurrentWidth && width == tracked.Snapshot.CurrentWidth)
                || tracked.Baseline is null
                || !metadata.TryGetValue(width, out var current))
            {
                continue;
            }

            if (!tracked.Baseline.TryGetValue(width, out var previous)
                || (previous.TileStamp is not null && current.TileStamp is not null and not "missing" && previous != current))
            {
                tracked.ConfirmedWidths.Add(width);
            }
        }

        tracked.Snapshot.CompletedWidths = [.. tracked.StoredWidths.Order()];
        tracked.Snapshot.ConfirmedWidths = [.. tracked.ConfirmedWidths.Order()];
    }

    private async Task<TrickplayLibrarySummary> BuildLibrarySummaryAsync()
    {
        var videoIds = _libraryManager.GetItemIds(
                new InternalItemsQuery
                {
                    MediaTypes = [MediaType.Video],
                    SourceTypes = [SourceType.Library],
                    IsVirtualItem = false,
                    IsFolder = false,
                    Recursive = true,
                    EnableTotalRecordCount = false
                })
            .ToHashSet();
        var itemIdsWithTrickplay = new HashSet<Guid>();
        var storedResolutionRecords = 0;
        var offset = 0;
        var partial = false;

        while (offset < SummaryMaximumRecords)
        {
            var limit = Math.Min(SummaryPageSize, SummaryMaximumRecords - offset);
            var page = await _trickplayManager.GetTrickplayItemsAsync(limit, offset).ConfigureAwait(false);
            foreach (var info in page)
            {
                if (videoIds.Contains(info.ItemId))
                {
                    storedResolutionRecords++;
                    itemIdsWithTrickplay.Add(info.ItemId);
                }
            }

            offset += page.Count;
            if (page.Count < limit)
            {
                break;
            }

            if (offset >= SummaryMaximumRecords)
            {
                partial = true;
            }
        }

        return new TrickplayLibrarySummary
        {
            Available = true,
            LibraryVideoCount = videoIds.Count,
            VideosWithTrickplay = itemIdsWithTrickplay.Count,
            StoredResolutionRecords = storedResolutionRecords,
            ConfiguredWidths = GetConfiguredWidths(),
            Partial = partial,
            UpdatedAtUtc = _timeProvider.GetUtcNow()
        };
    }

    [SuppressMessage(
        "Design",
        "CA1031",
        Justification = "Metadata reconciliation is best-effort and must not make the live monitoring endpoint fail.")]
    private async Task<Dictionary<int, MetadataEvidence>?> TryReadMetadataAsync(Guid itemId)
    {
        try
        {
            var resolutions = await _trickplayManager.GetTrickplayResolutions(itemId).ConfigureAwait(false);
            var item = _libraryManager.GetItemById(itemId);
            var result = new Dictionary<int, MetadataEvidence>();
            foreach (var pair in resolutions.Where(pair => pair.Value.ThumbnailCount > 0))
            {
                var info = pair.Value;
                string? stamp = null;
                if (item is not null)
                {
                    try
                    {
                        var saveWithMedia = _libraryManager.GetLibraryOptions(item).SaveTrickplayWithMedia;
                        var tilePath = await _trickplayManager.GetTrickplayTilePathAsync(item, pair.Key, 0, saveWithMedia).ConfigureAwait(false);
                        // A missing file is observable evidence; an unreadable file is not.
                        _ = File.GetAttributes(tilePath);
                        var tile = new FileInfo(tilePath);
                        stamp = string.Create(CultureInfo.InvariantCulture, $"{tile.LastWriteTimeUtc.Ticks}:{tile.Length}");
                    }
                    catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
                    {
                        stamp = "missing";
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                    {
                        LogMetadataReadFailure(_logger, ex);
                    }
                }

                result[pair.Key] = new MetadataEvidence(info.ThumbnailCount, info.Interval, info.TileWidth, info.TileHeight, info.Height, info.Bandwidth, stamp);
            }

            _hasLoggedMetadataFailure = false;
            return result;
        }
        catch (Exception ex)
        {
            if (!_hasLoggedMetadataFailure)
            {
                LogMetadataReadFailure(_logger, ex);
                _hasLoggedMetadataFailure = true;
            }

            return null;
        }
    }

    private void SetCachedStatus(TrickplayStatus status)
    {
        lock (_statusCacheSync)
        {
            _cachedStatus = CloneStatus(status);
        }
    }

    private TrickplayLibrarySummary? GetCachedSummary()
    {
        lock (_summaryCacheSync)
        {
            if (_cachedSummary is null)
            {
                return null;
            }

            var duration = _cachedSummary.Available ? SummaryCacheDuration : SummaryFailureCacheDuration;
            return _timeProvider.GetElapsedTime(_cachedSummaryTimestamp) < duration
                ? _cachedSummary
                : null;
        }
    }

    private void InvalidateSummary()
    {
        lock (_summaryCacheSync)
        {
            _cachedSummary = null;
        }
    }

    private int[] GetConfiguredWidths()
    {
        var configured = _configurationManager.Configuration.TrickplayOptions.WidthResolutions;
        return configured is { Length: > 0 }
            ? configured.Where(width => width > 0).Distinct().ToArray()
            : [320];
    }

    private static int? GetSourceWidth(BaseItem item)
    {
        if (item is not Video video)
        {
            return null;
        }

        var mediaSource = video.GetMediaSources(false)
            .FirstOrDefault(source => Guid.TryParse(source.Id, out var id) && id == video.Id);
        return mediaSource?.VideoStream?.Width;
    }

    private TrickplayProcessInfo? FindActiveJob()
    {
        TrickplayProcessInfo? oldestJob = null;

        foreach (var processDirectory in Directory.EnumerateDirectories("/proc"))
        {
            var name = Path.GetFileName(processDirectory);
            if (!int.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out var pid))
            {
                continue;
            }

            try
            {
                if (!TryReadProcessMetadata(processDirectory, out var parentPid, out var processStartTicks)
                    || parentPid != Environment.ProcessId)
                {
                    continue;
                }

                var args = ReadProcessArguments(processDirectory);
                if (!TrickplayProcessParser.TryParse(
                        pid,
                        processStartTicks,
                        args,
                        _applicationPaths.TempDirectory,
                        out var job)
                    || job is null)
                {
                    continue;
                }

                if (oldestJob is null || job.ProcessStartTicks < oldestJob.ProcessStartTicks)
                {
                    oldestJob = job;
                }
            }
            catch (Exception ex) when (ex is IOException
                                       or UnauthorizedAccessException
                                       or InvalidDataException
                                       or ArgumentException)
            {
                // Processes can disappear between directory enumeration and file access.
            }
        }

        return oldestJob;
    }

    private static bool TryReadProcessMetadata(
        string processDirectory,
        out int parentProcessId,
        out ulong processStartTicks)
    {
        parentProcessId = 0;
        processStartTicks = 0;

        var stat = File.ReadAllText(Path.Combine(processDirectory, "stat"));
        var commandEnd = stat.LastIndexOf(')');
        if (commandEnd < 0 || commandEnd + 2 >= stat.Length)
        {
            return false;
        }

        var fields = stat[(commandEnd + 2)..]
            .Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return fields.Length > 19
            && int.TryParse(fields[1], NumberStyles.None, CultureInfo.InvariantCulture, out parentProcessId)
            && ulong.TryParse(fields[19], NumberStyles.None, CultureInfo.InvariantCulture, out processStartTicks);
    }

    private static string[] ReadProcessArguments(string processDirectory)
    {
        var raw = File.ReadAllBytes(Path.Combine(processDirectory, "cmdline"));
        if (raw.Length > MaximumCommandLineBytes)
        {
            throw new InvalidDataException("Process command line exceeds the inspection limit.");
        }

        return Encoding.UTF8.GetString(raw)
            .Split('\0', StringSplitOptions.RemoveEmptyEntries);
    }

    private static long CountGeneratedFrames(TrickplayProcessInfo job)
    {
        try
        {
            if (!Directory.Exists(job.OutputDirectory))
            {
                return 0;
            }

            return Directory
                .EnumerateFiles(job.OutputDirectory, job.OutputMatcher.SearchPattern, SearchOption.TopDirectoryOnly)
                .LongCount(path => job.OutputMatcher.IsMatch(Path.GetFileName(path)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    private static TrickplayStatus CreateIdleStatus()
        => new()
        {
            Stage = IdleStage,
            Available = true
        };

    private static TrickplayStatus CreatePostExtractionStatus(TrackedExtraction tracked, string stage)
    {
        var status = CloneStatus(tracked.Snapshot);
        status.Stage = stage;
        status.Active = false;
        status.ImagesPerSecond = null;
        status.EtaSeconds = stage == CompletedStage ? 0D : null;

        if (stage == FinalizingStage)
        {
            status.Diagnostic = AppendDiagnostic(
                status.Diagnostic,
                "Waiting for newly saved Trickplay output to be confirmed for all required widths.");
        }

        return status;
    }

    private static TrickplayStatus CloneStatus(TrickplayStatus source)
        => new()
        {
            Stage = source.Stage,
            Available = source.Available,
            Active = source.Active,
            ItemId = source.ItemId,
            ItemName = source.ItemName,
            ProductionYear = source.ProductionYear,
            CurrentWidth = source.CurrentWidth,
            TargetWidths = [.. source.TargetWidths],
            CompletedWidths = [.. source.CompletedWidths],
            ConfirmedWidths = [.. source.ConfirmedWidths],
            GeneratedFrames = source.GeneratedFrames,
            ExpectedFrames = source.ExpectedFrames,
            ProgressPercent = source.ProgressPercent,
            ImageIntervalSeconds = source.ImageIntervalSeconds,
            ImagesPerSecond = source.ImagesPerSecond,
            ElapsedSeconds = source.ElapsedSeconds,
            EtaSeconds = source.EtaSeconds,
            Diagnostic = source.Diagnostic
        };

    private static string AppendDiagnostic(string? existing, string message)
        => string.IsNullOrWhiteSpace(existing) ? message : existing + " " + message;

    private void SetTerminalStage(TrackedExtraction tracked, string stage, long timestamp, string? diagnostic = null)
    {
        if (tracked.TerminalStage is not null)
        {
            return;
        }

        tracked.TerminalStage = stage;
        tracked.TerminalSince = timestamp;
        tracked.Snapshot.Diagnostic = AppendDiagnostic(tracked.Snapshot.Diagnostic, diagnostic ?? "Newly saved Trickplay output was confirmed for this item.");
        LogGenerationOutcome(_logger, tracked.Snapshot.ItemId, stage);
        _historyService.Record(CreateHistoryEntry(tracked, stage, tracked.Snapshot.Diagnostic));
    }

    private TrickplayHistoryEntry CreateHistoryEntry(TrackedExtraction tracked, string result, string? diagnostic)
    {
        var finishedAtUtc = _timeProvider.GetUtcNow();
        return new TrickplayHistoryEntry
        {
            ObservationId = tracked.ObservationId,
            ItemId = tracked.Snapshot.ItemId,
            ItemName = tracked.Snapshot.ItemName ?? "Unknown item",
            ProductionYear = tracked.Snapshot.ProductionYear,
            StartedAtUtc = tracked.StartedAtUtc,
            FinishedAtUtc = finishedAtUtc,
            DurationSeconds = Math.Max(0D, (finishedAtUtc - tracked.StartedAtUtc).TotalSeconds),
            Result = result,
            Widths = [.. tracked.ObservedWidths.Order()],
            Diagnostic = diagnostic
        };
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _statusGate.Dispose();
        _summaryGate.Dispose();
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Debug, Message = "Failed while reading Trickplay generation status.")]
    private static partial void LogStatusInspectionFailure(ILogger logger, Exception exception);

    [LoggerMessage(EventId = 2, Level = LogLevel.Debug, Message = "Failed to resolve the active Trickplay input to a library item.")]
    private static partial void LogLibraryResolutionFailure(ILogger logger, Exception exception);

    [LoggerMessage(EventId = 3, Level = LogLevel.Debug, Message = "Failed to read Jellyfin Trickplay metadata.")]
    private static partial void LogMetadataReadFailure(ILogger logger, Exception exception);

    [LoggerMessage(EventId = 4, Level = LogLevel.Debug, Message = "Failed to build the Trickplay library summary.")]
    private static partial void LogSummaryFailure(ILogger logger, Exception exception);

    [LoggerMessage(EventId = 5, Level = LogLevel.Information, Message = "Observed Trickplay outcome {Stage} for item {ItemId}.")]
    private static partial void LogGenerationOutcome(ILogger logger, Guid? itemId, string stage);

    private sealed record MetadataEvidence(int ThumbnailCount, int Interval, int TileWidth, int TileHeight, int Height, int Bandwidth, string? TileStamp);

    private sealed class TrackedExtraction
    {
        public TrackedExtraction(
            ProcessSampleKey key,
            TrickplayStatus snapshot,
            Dictionary<int, MetadataEvidence>? baseline,
            long lastMetadataCheck,
            DateTimeOffset startedAtUtc)
        {
            Key = key;
            Snapshot = snapshot;
            Baseline = baseline;
            StoredWidths = baseline?.Keys.ToHashSet() ?? [];
            LastMetadataCheck = lastMetadataCheck;
            StartedAtUtc = startedAtUtc;
        }

        public Guid ObservationId { get; } = Guid.NewGuid();

        public ProcessSampleKey Key { get; set; }

        public TrickplayStatus Snapshot { get; set; }

        public Dictionary<int, MetadataEvidence>? Baseline { get; }

        public HashSet<int> StoredWidths { get; set; }

        public HashSet<int> ObservedWidths { get; } = [];

        public HashSet<int> ConfirmedWidths { get; } = [];

        public bool ReplacingExisting { get; set; }

        public long LastMetadataCheck { get; set; }

        public DateTimeOffset StartedAtUtc { get; }

        public long? MissingSince { get; set; }

        public string? TerminalStage { get; set; }

        public long? TerminalSince { get; set; }
    }


}
