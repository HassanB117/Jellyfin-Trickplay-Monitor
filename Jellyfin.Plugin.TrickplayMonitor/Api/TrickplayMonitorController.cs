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

    /// <summary>
    /// Initializes a new instance of the <see cref="TrickplayMonitorController"/> class.
    /// </summary>
    /// <param name="monitor">Trickplay monitor service.</param>
    public TrickplayMonitorController(TrickplayMonitorService monitor)
    {
        _monitor = monitor;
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
}
