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
    /// <returns>Current trickplay generation status.</returns>
    [HttpGet("Status")]
    [ProducesResponseType(typeof(TrickplayStatus), StatusCodes.Status200OK)]
    public ActionResult<TrickplayStatus> GetStatus()
    {
        return Ok(_monitor.GetStatus());
    }
}
