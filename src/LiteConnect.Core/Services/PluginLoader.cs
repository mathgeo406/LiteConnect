using System.Reflection;
using System.Runtime.Loader;
using LiteConnect.Core.Abstractions;

namespace LiteConnect.Core.Services;

public sealed record LoadedPluginInfo(
    string Id,
    string Name,
    string ProtocolDisplayName,
    int DefaultPort,
    string AssemblyPath,
    IProtocolPlugin Instance);

/// <summary>
/// Discovers and loads <see cref="IProtocolPlugin"/> assemblies from the <c>plugins/</c> directory (Phase 4).
/// </summary>
public sealed class PluginLoader
{
    public string PluginsDirectory { get; }
    public List<LoadedPluginInfo> LoadedPlugins { get; } = [];
    public List<string> LoadErrors { get; } = [];

    public PluginLoader(IAppEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        PluginsDirectory = Path.Combine(environment.DataDirectory, "plugins");
        Directory.CreateDirectory(PluginsDirectory);
    }

    public void DiscoverAndLoad()
    {
        LoadedPlugins.Clear();
        LoadErrors.Clear();

        if (!Directory.Exists(PluginsDirectory))
            return;

        foreach (string dllPath in Directory.EnumerateFiles(PluginsDirectory, "*.dll", SearchOption.TopDirectoryOnly))
        {
            try
            {
                var alc = new AssemblyLoadContext(Path.GetFileNameWithoutExtension(dllPath), isCollectible: false);
                var asm = alc.LoadFromAssemblyPath(dllPath);

                foreach (var type in asm.GetTypes())
                {
                    if (type.IsAbstract || type.IsInterface || !typeof(IProtocolPlugin).IsAssignableFrom(type))
                        continue;

                    if (Activator.CreateInstance(type) is IProtocolPlugin plugin)
                    {
                        LoadedPlugins.Add(new LoadedPluginInfo(
                            plugin.Id,
                            plugin.Name,
                            plugin.ProtocolDisplayName,
                            plugin.DefaultPort,
                            dllPath,
                            plugin));
                    }
                }
            }
            catch (Exception ex)
            {
                LoadErrors.Add($"{Path.GetFileName(dllPath)}: {ex.Message}");
            }
        }
    }
}
