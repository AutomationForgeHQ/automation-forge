using Forge.Core.Installs;
using Forge.Core.Manifest;

namespace Forge.Core.Catalogue;

/// <summary>Why a component stays as it is although it was asked for, or was about to come along.</summary>
public enum HoldReason
{
    /// <summary>It, or something it needs, is paid and not on the account.</summary>
    NotOwned,
    /// <summary>The newest build of it, or of something it needs, is not one this account may install.</summary>
    NeedsLicence,
    /// <summary>Something it needs has no build for this Unreal Engine.</summary>
    NoBuild,
    /// <summary>Something it needs is pinned at an older version.</summary>
    Pinned,
    /// <summary>A project: something it needs comes from the engine or a copy of the project's own, and is older there.</summary>
    Elsewhere,
}

/// <summary>One component of a run, in the order it is installed. <paramref name="From"/> is null when it is not here yet.</summary>
public sealed record RunStep(string Id, string? From, string? To, bool Asked, string? Because);

/// <summary>A component left as it is, and why: "it needs MeshForge, which is pinned at 0.3.4. Unpin MeshForge first."</summary>
public sealed record RunHold(string Id, string Dependency, HoldReason Reason, string Why, bool Asked, bool WasInstalled, string Name)
{
    public string Message => $"{Name} was not {(WasInstalled ? "updated" : "installed")}: {Why}";
}

/// <summary>
/// What one update or install really changes (0.5.0-beta.9). The manifest names a plugin's dependencies without a minimum
/// version, so a plugin and what it needs are only known to work together when both are the newest: MeshForgeCloud 0.6.0
/// does not load with MeshForge 0.3.4. So whatever is asked for brings what it needs (the manifest closure) and the
/// installed plugins that need any of it and have an update waiting, dependencies first. What cannot come (pinned, not for
/// this account, from the engine of a project) holds back only what needs it, with a sentence that says why. A pure
/// function over <see cref="PlanInputs"/>, shared by the window, the track planner and `forge`.
/// </summary>
public sealed record UpdateRun(IReadOnlyList<RunStep> Steps, IReadOnlyList<RunHold> Held, IReadOnlyList<string> Stays)
{
    public static readonly UpdateRun Empty = new([], [], []);

    /// <summary>The components to install, dependencies first.</summary>
    public IReadOnlyList<string> Ids => Steps.Select(s => s.Id).ToList();

    /// <summary>What goes with it and was not asked for.</summary>
    public IEnumerable<RunStep> Along => Steps.Where(s => !s.Asked);

    private Func<string, string> NameOf { get; init; } = id => id;

    /// <summary>"Also updates MeshForge and Agent access for MeshForge." Empty when nothing goes along.</summary>
    public string AlsoLine
    {
        get
        {
            var updates = Along.Where(s => s.From is not null).Select(s => NameOf(s.Id)).ToList();
            var installs = Along.Where(s => s.From is null).Select(s => NameOf(s.Id)).ToList();
            var line = updates.Count > 0 ? $"Also updates {Join(updates)}." : "";
            return installs.Count == 0 ? line : $"{line}{(line.Length > 0 ? " " : "")}Also installs {Join(installs)}.";
        }
    }

    /// <summary>What a page says beside the button, before it is pressed. Empty when only the row itself changes.</summary>
    public string Preview
    {
        get
        {
            var asked = Held.Where(h => h.Asked).ToList();
            return asked.Count > 0 && !Steps.Any(s => s.Asked) ? $"Cannot be updated yet: {asked[0].Why}" : Details;
        }
    }

    /// <summary>The same for many tools at once, so each one that waits is named.</summary>
    public string Details =>
        string.Join(" ", new[] { AlsoLine }.Concat(Held.Select(h => $"{h.Name} stays as it is: {h.Why}")).Concat(Stays).Where(l => l.Length > 0));

    /// <summary>"A", "A and B", "A, B and C".</summary>
    internal static string Join(IReadOnlyList<string> names) =>
        names.Count < 2 ? string.Concat(names) : $"{string.Join(", ", names.Take(names.Count - 1))} and {names[^1]}";

    /// <summary>What was left as it is, and why: said after the run, so it is the last thing on screen.</summary>
    public IReadOnlyList<string> LeftLines => Held.Select(h => h.Message).Concat(Stays).ToList();

    /// <summary>
    /// The run for <paramref name="asked"/> on the target of <paramref name="inputs"/>. Asking for a pinned component by name
    /// updates it; a pinned one is never taken along. <paramref name="nameOf"/>: how a component is called in the sentences
    /// (its catalogue name without one).
    /// </summary>
    public static UpdateRun For(IEnumerable<string> asked, PlanInputs inputs, Func<string, string>? nameOf = null)
    {
        var m = inputs.Manifest;
        var name = nameOf ?? inputs.Catalogue.ComponentName;
        var wanted = asked.Where(id => m.Plugin(id) is not null).Select(id => m.Plugin(id)!.Id).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var askedFor = new HashSet<string>(wanted, StringComparer.OrdinalIgnoreCase);
        var steps = new Dictionary<string, RunStep>(StringComparer.OrdinalIgnoreCase);
        var order = new List<string>();
        var held = new Dictionary<string, RunHold>(StringComparer.OrdinalIgnoreCase);
        var stays = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        VersionInfo? Newest(PluginInfo p) => p.Latest(inputs.Engine, inputs.Channel);
        string? Have(string id) => inputs.Installed.TryGetValue(id, out var v) ? v : null;

        void Add(PluginInfo p, string? to, string? because)
        {
            if (steps.ContainsKey(p.Id)) return;
            steps[p.Id] = new RunStep(p.Id, Have(p.Id), to, askedFor.Contains(p.Id), because);
            order.Add(p.Id);
        }

        // What stops a component this one needs from being its newest here; null when it is, or can become it in this run.
        (HoldReason reason, string why)? Blocks(PluginInfo p)
        {
            var have = Have(p.Id);
            var newest = Newest(p);
            if (have is null && inputs.ProvidedElsewhere.TryGetValue(p.Id, out var there))
                return there.Length > 0 && newest is not null && TrackPlanner.IsNewer(newest.Version, there)
                    ? (HoldReason.Elsewhere, $"it needs {name(p.Id)}, and this project uses {there} from its engine or a copy of its own. Update that one to {newest.Version} first.")
                    : null;
            if (have is not null && (newest is null || !TrackPlanner.IsNewer(newest.Version, have))) return null;
            if (newest is null) return (HoldReason.NoBuild, $"it needs {name(p.Id)}, which has no build for Unreal Engine {inputs.Engine} yet.");
            var build = FreeTiers.BuildFor(p, inputs);
            if (build is null && FreeTiers.AccessOf(p, inputs) == PaidAccess.NotOwned)
                return (HoldReason.NotOwned, $"it needs {name(p.Id)}, which is not on your account.");
            // The free version from before it was paid is older than what this one was made for.
            var older = build is not null && FreeTiers.AccessOf(p, inputs) == PaidAccess.KeepsFree && TrackPlanner.IsNewer(newest.Version, build.Version);
            if (build is null || older || have is not null && !TrackPlanner.IsNewer(build.Version, have))
                return (HoldReason.NeedsLicence, $"it needs {name(p.Id)} {newest.Version}, which this account needs a licence for.");
            if (have is not null && inputs.Pins.ContainsKey(p.Id) && !askedFor.Contains(p.Id))
                return (HoldReason.Pinned, $"it needs {name(p.Id)}, which is pinned at {have}. Unpin {name(p.Id)} first.");
            return null;
        }

        void Hold(PluginInfo p, string dependency, HoldReason reason, string why) =>
            held.TryAdd(p.Id, new RunHold(p.Id, dependency, reason, why, askedFor.Contains(p.Id), Have(p.Id) is not null, name(p.Id)));

        void Take(PluginInfo p, string? because)
        {
            if (!seen.Add(p.Id)) return;
            var have = Have(p.Id);
            var newest = Newest(p);
            var build = FreeTiers.BuildFor(p, inputs);
            // Nothing is built for this engine: the run says so itself.
            if (newest is null) { Add(p, null, because); return; }
            // Already the one it would get: it stays, and what it needs still comes when that is older or gone (the mix an
            // earlier version could leave behind).
            var current = have is not null && (build ?? newest).Version == have;
            if (!current && build is null)
            {
                var reason = FreeTiers.AccessOf(p, inputs) == PaidAccess.NotOwned ? HoldReason.NotOwned : HoldReason.NeedsLicence;
                Hold(p, p.Id, reason, reason == HoldReason.NotOwned ? "it is not on your account."
                    : FreeTiers.NeedsLicenceLine(name(p.Id), newest.Version, FreeTiers.TierOf(p.Id, inputs), FreeTiers.FloorOf(p.Id, inputs)));
                return;
            }
            // A free-tier copy never goes back to an older build (FreeTiers.OffersUpdate): nothing to do.
            if (!current && have is not null && FreeTiers.AccessOf(p, inputs) is PaidAccess.FreeTier or PaidAccess.KeepsFree && !TrackPlanner.IsNewer(build!.Version, have)) return;
            var needs = m.Closure(p).Where(d => d.Id != p.Id).ToList();
            foreach (var d in needs)
                if (Blocks(d) is { } b)
                {
                    if (current) Add(p, build?.Version, because); else Hold(p, d.Id, b.reason, b.why);
                    return;
                }

            var changed = new List<PluginInfo>();
            foreach (var d in needs)
            {
                if (steps.ContainsKey(d.Id)) continue;
                var there = Have(d.Id);
                if (there is null && inputs.ProvidedElsewhere.ContainsKey(d.Id)) continue;
                var to = FreeTiers.BuildFor(d, inputs);
                if (to is null || there is not null && !TrackPlanner.IsNewer(to.Version, there)) continue;
                seen.Add(d.Id);
                Add(d, to.Version, p.Id);
                changed.Add(d);
            }
            Add(p, build?.Version, because);
            if (!current) changed.Add(p);
            foreach (var c in changed) TakeDependents(c);
        }

        // The installed plugins that need this one and have an update waiting: the version they are at was built for the old one.
        void TakeDependents(PluginInfo changed)
        {
            foreach (var id in inputs.Installed.Keys.Order(StringComparer.OrdinalIgnoreCase))
            {
                if (seen.Contains(id) || askedFor.Contains(id) || m.Plugin(id) is not { } p) continue;
                if (!m.Closure(p).Any(d => d.Id == changed.Id && d.Id != p.Id)) continue;
                if (TrackPlanner.NewerVersion(p.Id, inputs) is not null) { Take(p, changed.Id); continue; }
                if (Newest(p) is not { } newest || !TrackPlanner.IsNewer(newest.Version, inputs.Installed[id]) || !seen.Add(p.Id)) continue;
                stays.Add(inputs.Pins.ContainsKey(p.Id)
                    ? $"{name(p.Id)} is pinned, so it stays at {inputs.Installed[id]}. If Unreal does not start, unpin and update it."
                    : FreeTiers.WaitsFor(p, inputs) is { } first
                        ? $"{name(p.Id)} stays at {inputs.Installed[id]}: it goes with {name(first.Id)}, which this account needs a licence for. If Unreal does not start, remove both."
                    : $"{name(p.Id)} stays at {inputs.Installed[id]}: this account needs a licence for {newest.Version}. If Unreal does not start, remove it.");
            }
        }

        foreach (var id in wanted) Take(m.Plugin(id)!, null);

        // Dependencies first, else the order they were asked for.
        var sorted = new List<RunStep>();
        var placed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var id in order)
            foreach (var p in m.Closure(m.Plugin(id)!))
                if (steps.TryGetValue(p.Id, out var step) && placed.Add(p.Id)) sorted.Add(step);
        return new UpdateRun(sorted, held.Values.ToList(), stays) { NameOf = name };
    }

    /// <summary>
    /// An engine's tool changed, and a project on that engine keeps its own older copy of something that needs it (Kovati Hub
    /// put it there, because the engine has the rest). The run of an engine does not write into projects, so each one is
    /// named: "Game has its own MeshForgeCloud, made for the older version. Update it there before you open Game."
    /// </summary>
    public static IReadOnlyList<string> ProjectsLeftBehind(Manifest.Manifest manifest, IEnumerable<InstalledPlugin> receipts, string engine, string channel,
        IReadOnlyCollection<string> changed, Func<string, string>? nameOf = null)
    {
        var name = nameOf ?? (id => id);
        var lines = new List<string>();
        foreach (var root in receipts.Where(r => r.TargetKind == "project" && r.Engine == engine).GroupBy(r => r.TargetRoot, StringComparer.OrdinalIgnoreCase))
        {
            var here = root.Select(r => r.Plugin).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var behind = root.Where(r => manifest.Plugin(r.Plugin) is { } p && p.Latest(engine, channel) is { } newest && TrackPlanner.IsNewer(newest.Version, r.Version)
                                         && manifest.Closure(p).Any(d => d.Id != p.Id && !here.Contains(d.Id) && changed.Contains(d.Id, StringComparer.OrdinalIgnoreCase)))
                .Select(r => name(manifest.Plugin(r.Plugin)!.Id)).Order(StringComparer.OrdinalIgnoreCase).ToList();
            // <project>\Plugins\AutomationForge
            if (behind.Count == 0 || Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(root.Key.TrimEnd('\\', '/')))) is not { Length: > 0 } project) continue;
            lines.Add($"{project} has its own {Join(behind)}, made for the older version. Update {(behind.Count == 1 ? "it" : "them")} there before you open {project}.");
        }
        return lines;
    }
}

/// <summary>
/// Follows a run while it installs: when a component fails, what needs it is not installed over it, and a component left
/// behind by one that did change is named at the end.
/// </summary>
public sealed class RunGuard(Manifest.Manifest manifest)
{
    private readonly HashSet<string> _failed = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _changed = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _leftBehind = [];

    /// <summary>The component that failed and that this one needs, or null: then it may be installed.</summary>
    public string? HeldBy(string id) => Needs(id).FirstOrDefault(_failed.Contains);

    public void Changed(string id) => _changed.Add(id);

    /// <summary>It failed, or was held back. <paramref name="wasInstalled"/>: an older version of it is still here.</summary>
    public void Failed(string id, bool wasInstalled)
    {
        if (_failed.Add(id) && wasInstalled) _leftBehind.Add(id);
    }

    /// <summary>It was stopped before these were reached: none of them changed.</summary>
    public void Stopped(IEnumerable<(string Id, bool WasInstalled)> rest)
    {
        foreach (var (id, wasInstalled) in rest) Failed(id, wasInstalled);
    }

    /// <summary>"it needs MeshForge, which could not be installed." for something held back.</summary>
    public static string WhyHeld(string dependency) => $"it needs {dependency}, which could not be installed.";

    /// <summary>An older version left beside a dependency that did change may not load: say so before Unreal is opened.</summary>
    public string? Warning(Func<string, string>? nameOf = null)
    {
        var name = nameOf ?? (id => id);
        var behind = _leftBehind.Where(id => Needs(id).Any(_changed.Contains)).Select(name).ToList();
        if (behind.Count == 0) return null;
        return $"{UpdateRun.Join(behind)} {(behind.Count == 1 ? "is" : "are")} still the older version, and what {(behind.Count == 1 ? "it needs" : "they need")} was updated. Update again before you open Unreal.";
    }

    private IEnumerable<string> Needs(string id) =>
        manifest.Plugin(id) is { } p ? manifest.Closure(p).Where(d => d.Id != p.Id).Select(d => d.Id) : [];
}
