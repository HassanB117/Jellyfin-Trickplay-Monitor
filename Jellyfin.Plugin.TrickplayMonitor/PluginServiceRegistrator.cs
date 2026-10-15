using Jellyfin.Plugin.TrickplayMonitor.Services;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using Microsoft.Extensions.DependencyInjection;

namespace Jellyfin.Plugin.TrickplayMonitor;

/// <summary>
/// Registers Trickplay Monitor services with Jellyfin.
/// </summary>
public sealed class PluginServiceRegistrator : IPluginServiceRegistrator
{
    /// <inheritdoc />
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        serviceCollection.AddSingleton<TrickplayHistoryService>();
        serviceCollection.AddSingleton<TrickplayIntegrityService>();
        serviceCollection.AddSingleton<TrickplayMonitorService>();
        serviceCollection.AddHostedService<TrickplayMonitorWorker>();
    }
}
