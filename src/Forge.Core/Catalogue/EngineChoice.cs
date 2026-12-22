using Forge.Core.Engines;
using Forge.Core.Manifest;

namespace Forge.Core.Catalogue;

/// <summary>
/// Which engine Kovati Hub opens on and `forge` uses when none is named, and what is said about a plugin on an engine
/// it has no build for. A machine with a newer Unreal Engine than any plugin has a build for opened on that engine, and
/// there was nothing to install (Hub 0.4.5, 027d6ce and e7928ee).
/// </summary>
public static class EngineChoice
{
    /// <summary>
    /// The first engine in the list (newest first) that at least one plugin has a build for; the first engine when
    /// none has, so what is installed there still shows. Null only when no engine is installed.
    /// </summary>
    public static EngineInstall? Default(IReadOnlyList<EngineInstall> engines, Manifest.Manifest manifest, string channel) =>
        engines.FirstOrDefault(e => manifest.BuiltFor(e.Version, channel) > 0) ?? engines.FirstOrDefault();

    /// <summary>
    /// The engine `forge` uses without --engine or --project, and the line that says so when a newer one was passed over.
    /// Without a manifest (none on disk yet) the newest engine, as before.
    /// </summary>
    public static (EngineInstall? Engine, string? Note) ForCommandLine(IReadOnlyList<EngineInstall> engines, Manifest.Manifest? manifest, string channel)
    {
        var best = manifest is null ? engines.FirstOrDefault() : Default(engines, manifest, channel);
        return best is null || best.Version == engines[0].Version
            ? (best, null)
            : (best, $"There are no Kovati builds for UE {engines[0].Version} yet, so this uses UE {best.FullVersion}. Name another engine with --engine.");
    }

    /// <summary>The engine versions a plugin has a build for on a channel, oldest first.</summary>
    public static IReadOnlyList<string> BuiltFor(PluginInfo plugin, string channel) =>
        plugin.Versions.Select(v => v.Engine).Distinct(StringComparer.Ordinal)
            .Where(e => e.Length > 0 && plugin.Latest(e, channel) is not null)
            .OrderBy(e => e, VersionOrder.Instance)
            .ToList();

    /// <summary>What stands in for a version when the chosen engine has no build: "built for Unreal Engine 5.8".</summary>
    public static string NoBuildLine(IReadOnlyList<string> builtFor) =>
        builtFor.Count > 0 ? $"built for Unreal Engine {string.Join(", ", builtFor)}" : "no release yet";

    /// <summary>The status beside it: "not built for Unreal Engine 5.9 yet".</summary>
    public static string NoBuildStatus(string engine, IReadOnlyList<string> builtFor) =>
        builtFor.Count > 0 ? $"not built for Unreal Engine {engine} yet" : "not released";

    /// <summary>The version column of `forge list`: the version, "UE 5.8 only", or "no release yet".</summary>
    public static string ListColumn(PluginInfo plugin, string engine, string channel) =>
        plugin.Latest(engine, channel) is { } latest ? latest.Version
        : BuiltFor(plugin, channel) is { Count: > 0 } built ? $"UE {string.Join(", ", built)} only"
        : "no release yet";

    /// <summary>`forge install` on a plugin without a build for the engine, with the engines it is built for.</summary>
    public static string SkippedLine(PluginInfo plugin, string engine, string channel) =>
        $"skipped: {plugin.Id} has no {channel} release for UE {engine}"
        + (BuiltFor(plugin, channel) is { Count: > 0 } built ? $"; it is built for UE {string.Join(", ", built)}" : "");

    /// <summary>
    /// `forge uninstall` on a plugin that is not on the target: which target that was, and where the receipts say it is.
    /// Without --engine the engine follows the channel, so the one looked at can differ from the one installed into.
    /// </summary>
    public static string NotInstalledLine(string plugin, Installs.InstallTarget target, IEnumerable<Installs.InstalledPlugin> receipts)
    {
        var elsewhere = receipts.Where(r => r.TargetKind == "engine" && r.Engine.Length > 0 && !target.Holds(r.TargetRoot)
                                            && string.Equals(r.Plugin, plugin, StringComparison.OrdinalIgnoreCase))
            .Select(r => r.Engine).Distinct(StringComparer.Ordinal).OrderBy(e => e, VersionOrder.Instance).ToList();
        return $"not installed in {target.Label}: {plugin}"
            + (elsewhere.Count > 0 ? $"; it is installed in UE {string.Join(", ", elsewhere)} (use --engine {elsewhere[^1]})" : "");
    }
}

/// <summary>
/// The engine the window opens on, from start to the first list of tools: whether a person (or --engine, or the target
/// remembered from last time) has settled it, and whether a change under way is Kovati Hub's own. Only a person's choice
/// is remembered. Kept apart from the window so it can be tested without one.
/// </summary>
public sealed class OpeningEngine
{
    private int _byHub;

    private bool _byPerson;

    /// <summary>The target is chosen: Kovati Hub no longer moves it by itself.</summary>
    public bool Settled { get; private set; }

    /// <summary>The change of engine or target happening now is Kovati Hub's own: not a choice, and not remembered.</summary>
    public bool ByHub => _byHub > 0;

    /// <summary>Named with --engine, remembered from last time and still here, or installed into.</summary>
    public void Settle() => Settled = _byPerson = true;

    /// <summary>The engine or the target changed. A person's change settles it.</summary>
    public void Changed() { if (!ByHub) Settle(); }

    /// <summary>Run a change that is Kovati Hub's own.</summary>
    public void Do(Action change)
    {
        _byHub++;
        try { change(); }
        finally { _byHub--; }
    }

    /// <summary>
    /// The first list of tools says which engines have builds: the engine to move to, once, or null to stay. Later lists
    /// never move a window somebody is using.
    /// </summary>
    public EngineInstall? Choose(IReadOnlyList<EngineInstall> engines, Manifest.Manifest? manifest, string channel, EngineInstall? current)
    {
        if (Settled || manifest is null) return null;
        Settled = true;
        return EngineChoice.Default(engines, manifest, channel) is { } best && best != current ? best : null;
    }

    /// <summary>
    /// The channel changed. The engine Kovati Hub opened on by itself may have builds on the old channel only: then the
    /// engine to move to, else null. An engine a person chose stays.
    /// </summary>
    public EngineInstall? ChooseForChannel(IReadOnlyList<EngineInstall> engines, Manifest.Manifest? manifest, string channel, EngineInstall? current)
    {
        if (!Settled || _byPerson || manifest is null || current is null || manifest.BuiltFor(current.Version, channel) > 0) return null;
        return EngineChoice.Default(engines, manifest, channel) is { } best && manifest.BuiltFor(best.Version, channel) > 0 ? best : null;
    }
}
