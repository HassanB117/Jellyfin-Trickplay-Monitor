using MediaBrowser.Controller;
using Microsoft.Extensions.Hosting;

namespace Jellyfin.Plugin.TrickplayMonitor.Services;

/// <summary>
/// Observes Trickplay independently of dashboard requests.
/// </summary>
public sealed class TrickplayMonitorWorker : BackgroundService
{
    private readonly TrickplayMonitorService _monitor;
    private readonly TrickplayHistoryService _history;
    private readonly IServerApplicationHost _applicationHost;

    /// <summary>
    /// Initializes a new instance of the <see cref="TrickplayMonitorWorker"/> class.
    /// </summary>
    public TrickplayMonitorWorker(
        TrickplayMonitorService monitor,
        TrickplayHistoryService history,
        IServerApplicationHost applicationHost)
    {
        _monitor = monitor;
        _history = history;
        _applicationHost = applicationHost;
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (_applicationHost.ApplicationVersion.Major != 12)
        {
            _monitor.SetUnsupportedVersion();
            return;
        }

        _history.RecoverInterruptedObservations();
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                var status = await _monitor.ObserveAsync(stoppingToken).ConfigureAwait(false);
                await Task.Delay(GetObservationDelay(status.Stage), stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // In-flight checkpoints explain interrupted observations after the next startup.
        }
    }

    internal static TimeSpan GetObservationDelay(string stage)
        => TimeSpan.FromSeconds(stage is "Idle" or "Unavailable" ? 5 : 1);
}
