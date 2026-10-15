using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Jellyfin.Plugin.TrickplayMonitor.Configuration;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;

namespace Jellyfin.Plugin.TrickplayMonitor;

/// <summary>
/// Main Trickplay Monitor plugin.
/// </summary>
[SuppressMessage("Naming", "CA1724", Justification = "Plugin is the required Jellyfin plugin entry-point convention.")]
public sealed class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages
{
    /// <summary>
    /// Initializes a new instance of the <see cref="Plugin"/> class.
    /// </summary>
    /// <param name="applicationPaths">Jellyfin application paths.</param>
    /// <param name="xmlSerializer">Jellyfin XML serializer.</param>
    public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
        : base(applicationPaths, xmlSerializer)
    {
        Instance = this;
    }

    /// <inheritdoc />
    public override string Name => "Trickplay Monitor";

    /// <inheritdoc />
    public override string Description => "Background progress, observed history, and tile-file checks for Jellyfin 12 Trickplay generation.";

    /// <inheritdoc />
    public override Guid Id => Guid.Parse("3f3dc06b-8c39-4fe1-9053-f5c8340d18a6");

    /// <summary>
    /// Gets the current plugin instance.
    /// </summary>
    public static Plugin? Instance { get; private set; }

    /// <inheritdoc />
    public IEnumerable<PluginPageInfo> GetPages()
    {
        yield return new PluginPageInfo
        {
            Name = "TrickplayMonitor",
            DisplayName = "Trickplay Monitor",
            EnableInMainMenu = true,
            EmbeddedResourcePath = string.Format(
                CultureInfo.InvariantCulture,
                "{0}.Configuration.monitor.html",
                GetType().Namespace)
        };
    }
}
