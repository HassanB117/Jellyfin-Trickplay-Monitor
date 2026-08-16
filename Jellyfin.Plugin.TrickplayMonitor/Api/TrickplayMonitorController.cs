using System.Net.Mime;
using Jellyfin.Plugin.TrickplayMonitor.Models;
using Jellyfin.Plugin.TrickplayMonitor.Services;
using MediaBrowser.Common.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.TrickplayMonitor.Api;

/// <summary>
/// Trickplay Monitor API.
/// </summary>
[ApiController]
[Authorize(Policy = Policies.RequiresElevation)]
[Route("TrickplayMonitor")]
[Produces(MediaTypeNames.Application.Json)]
public sealed class TrickplayMonitorController : ControllerBase
{
    private readonly TrickplayMonitorService _monitor;
    private readonly TrickplayHistoryService _history;
    private readonly TrickplayIntegrityService _integrity;

    /// <summary>
    /// Initializes a new instance of the <see cref="TrickplayMonitorController"/> class.
    /// </summary>
    /// <param name="monitor">Trickplay monitor service.</param>
    /// <param name="history">Bounded history service.</param>
    /// <param name="integrity">On-demand integrity service.</param>
    public TrickplayMonitorController(
        TrickplayMonitorService monitor,
        TrickplayHistoryService history,
        TrickplayIntegrityService integrity)
    {
        _monitor = monitor;
        _history = history;
        _integrity = integrity;
    }

    /// <summary>
    /// Gets the current trickplay generation status.
    /// </summary>
    /// <param name="cancellationToken">Request cancellation token.</param>
    /// <returns>Current trickplay generation status.</returns>
    [HttpGet("Status")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [ProducesResponseType(typeof(TrickplayStatus), StatusCodes.Status200OK)]
    public async Task<ActionResult<TrickplayStatus>> GetStatus(CancellationToken cancellationToken)
    {
        return Ok(await _monitor.GetStatusAsync(cancellationToken).ConfigureAwait(false));
    }

    /// <summary>
    /// Gets the cached Trickplay library metadata summary.
    /// </summary>
    /// <param name="cancellationToken">Request cancellation token.</param>
    /// <returns>Trickplay library summary.</returns>
    [HttpGet("LibrarySummary")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [ProducesResponseType(typeof(TrickplayLibrarySummary), StatusCodes.Status200OK)]
    public async Task<ActionResult<TrickplayLibrarySummary>> GetLibrarySummary(CancellationToken cancellationToken)
    {
        return Ok(await _monitor.GetLibrarySummaryAsync(cancellationToken).ConfigureAwait(false));
    }

    /// <summary>
    /// Gets the bounded observed generation history.
    /// </summary>
    [HttpGet("History")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [ProducesResponseType(typeof(IReadOnlyList<TrickplayHistoryEntry>), StatusCodes.Status200OK)]
    public ActionResult<IReadOnlyList<TrickplayHistoryEntry>> GetHistory()
    {
        return Ok(_history.GetHistory());
    }

    /// <summary>
    /// Runs a read-only integrity check for one item.
    /// </summary>
    [HttpGet("Integrity/{itemId:guid}")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [ProducesResponseType(typeof(TrickplayIntegrityReport), StatusCodes.Status200OK)]
    public async Task<ActionResult<TrickplayIntegrityReport>> GetIntegrity(
        Guid itemId,
        CancellationToken cancellationToken)
    {
        return Ok(await _integrity.CheckAsync(itemId, cancellationToken).ConfigureAwait(false));
    }
}
