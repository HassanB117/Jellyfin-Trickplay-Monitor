using System.Diagnostics.CodeAnalysis;
using Jellyfin.Plugin.TrickplayMonitor.Models;
using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.TrickplayMonitor.Configuration;

/// <summary>
/// Trickplay Monitor configuration.
/// </summary>
public sealed class PluginConfiguration : BasePluginConfiguration
{
    /// <summary>
    /// Gets or sets the bounded generation history.
    /// </summary>
    [SuppressMessage("Performance", "CA1819", Justification = "Jellyfin plugin configuration serialization requires a concrete collection.")]
    public TrickplayHistoryEntry[] History { get; set; } = [];

    /// <summary>
    /// Gets or sets bounded checkpoints for observations interrupted by a server restart.
    /// </summary>
    [SuppressMessage("Performance", "CA1819", Justification = "Jellyfin plugin configuration serialization requires a concrete collection.")]
    public TrickplayHistoryEntry[] InFlight { get; set; } = [];
}
