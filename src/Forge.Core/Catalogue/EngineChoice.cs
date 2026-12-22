using Forge.Core.Engines;
using Forge.Core.Manifest;

namespace Forge.Core.Catalogue;

/// <summary>
/// Which engine the hub opens on, and which engines a plugin is built for. A machine with a newer Unreal Engine than
/// any plugin has a build for opened on that engine, and every row read "not released".
/// </summary>
public static class EngineChoice
{
    /// <summary>
    /// The first engine in the list (newest first) that at least one plugin has a build for; the first engine when
    /// none has, so the hub still shows what is installed there. Null only when no engine is installed.
    /// </summary>
    public static EngineInstall? Default(IReadOnlyList<EngineInstall> engines, Manifest.Manifest manifest, string channel) =>
        engines.FirstOrDefault(e => manifest.Plugins.Any(p => p.Latest(e.Version, channel) is not null)) ?? engines.FirstOrDefault();

    /// <summary>The engine versions a plugin has a build for on a channel, oldest first.</summary>
    public static IReadOnlyList<string> BuiltFor(PluginInfo plugin, string channel) =>
        plugin.Versions.Select(v => v.Engine).Distinct(StringComparer.Ordinal)
            .Where(e => e.Length > 0 && plugin.Latest(e, channel) is not null)
            .OrderBy(e => System.Version.TryParse(e, out var v) ? v : new System.Version(0, 0))
            .ToList();
}
