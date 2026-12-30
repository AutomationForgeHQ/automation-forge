using Forge.Core.Manifest;

namespace Forge.Core.Catalogue;

/// <summary>How this account may have one component.</summary>
public enum PaidAccess
{
    /// <summary>Not a paid plugin: free, added to the account on the first install.</summary>
    Free,
    /// <summary>Paid, and held by a licensed route; or, when the account service did not say how it is held, held or installed
    /// here at all. Any build, the newest.</summary>
    Full,
    /// <summary>Paid, not held licensed, and it has a free tier with a build for this engine: that build, which runs as Lite (or a trial).</summary>
    FreeTier,
    /// <summary>Paid with a free tier, but every build for this engine is below its floor: only a licence downloads them.</summary>
    NeedsLicence,
    /// <summary>Paid, no free tier, not on the account.</summary>
    NotOwned,
    /// <summary>Paid now, and added to the account while it was free: the versions from that time stay, and no paid one comes.</summary>
    KeepsFree,
}

/// <summary>
/// A paid plugin's free tier (the account API's `tier`, `tierSince` and per-build `freeTier`; GET me `licensed`), as pure
/// functions over <see cref="PlanInputs"/>. A paid plugin is installable when the account holds it licensed, or when its
/// offer has a tier and the build to install has `freeTier: true`. Without those fields (an older API, the account
/// catalogue not read yet) everything is as it was: a paid plugin installs only when the account holds it.
///
/// A paid plugin without a free tier that the account holds without a licence was added while it was free: it keeps the
/// free versions and is asked to buy the paid ones. A copy that is only installed here is asked the same (Hub 0.4.7).
/// </summary>
public static class FreeTiers
{
    /// <summary>Held by a licensed route. When the account service did not say (<see cref="PlanInputs.Licensed"/> null), holding it is enough.</summary>
    public static bool IsLicensed(string id, PlanInputs inputs) =>
        inputs.Licensed is { } licensed ? licensed.Contains(id) : inputs.Owned.Contains(id);

    /// <summary>
    /// The paid plugins this account holds licensed: what the account service said (GET me `licensed`), and what the
    /// licence on this computer lists as current, so a purchase counts as soon as the licence refresh brings it, before
    /// what the account holds is read again. Null when the account service did not say and the licence lists nothing
    /// current: then holding counts, the rule before free tiers.
    ///
    /// When the account service did not say (offline: what the account holds could not be read either) but the licence on
    /// this computer lists a product as current (or in its offline grace), that product counts as licensed, beside whatever
    /// the account is known to hold (<paramref name="owned"/>). Otherwise a bought copy read as Lite with "Buy Full" next to
    /// "Offline, 5 days left" (Hub 0.4.5, 396cdc2).
    /// </summary>
    public static IReadOnlySet<string>? LicensedNow(IReadOnlySet<string>? fromAccount, Licence.LicenceSnapshot? licence, IReadOnlySet<string>? owned = null)
    {
        var fromLicence = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (licence is not null)
            foreach (var id in licence.Payload?.Products.Keys ?? Enumerable.Empty<string>())
                if (licence.For(id).CountsAsLicensed) fromLicence.Add(id);
        if (fromAccount is null)
        {
            if (fromLicence.Count == 0) return null;
            fromLicence.UnionWith(owned ?? Enumerable.Empty<string>());
            return fromLicence;
        }
        var set = new HashSet<string>(fromAccount, StringComparer.OrdinalIgnoreCase);
        set.UnionWith(fromLicence);
        return set;
    }

    /// <summary>
    /// Whether a paid plugin's licence line may show. Installed here, or licensed: always. Otherwise not when every build
    /// for this engine is below the free tier's floor, since nothing there "runs as Lite" (Restore licence stays), and not
    /// signed out: there is no Full to get back for a tool that was never here. Hub 0.4.5 PluginRowState.LicenceLine.
    /// </summary>
    public static bool ShowsLicenceLine(PaidAccess access, bool installed, Licence.ProductLicence licence) =>
        installed || licence.CountsAsLicensed
        || access != PaidAccess.NeedsLicence && licence.Standing != Licence.LicenceStanding.SignedOut;

    /// <summary>
    /// Buying is what is missing: a paid plugin with a build for this engine that the account may not have. One without a
    /// build here is not a matter of buying (Hub 0.4.5, e7928ee).
    /// </summary>
    public static bool NeedsBuying(PluginInfo plugin, PlanInputs inputs) =>
        plugin.Latest(inputs.Engine, inputs.Channel) is not null
        && NothingToHave(plugin, inputs);

    /// <summary>Paid, and there is no build of it here that this account may have.</summary>
    public static bool NothingToHave(PluginInfo plugin, PlanInputs inputs) =>
        AccessOf(plugin, inputs) switch
        {
            PaidAccess.NotOwned or PaidAccess.NeedsLicence => true,
            PaidAccess.KeepsFree => FreeBuild(plugin, inputs) is null,
            _ => false,
        };

    /// <summary>
    /// Whether a component's row offers an update. A free-tier copy never "updates" to an older build: its newest free-tier
    /// build can be older than what is installed. Everything else follows the newest build of its channel, as before.
    /// </summary>
    public static bool OffersUpdate(string? installed, string? offered, bool freeTier) =>
        installed is not null && offered is not null && (freeTier ? TrackPlanner.IsNewer(offered, installed) : installed != offered);

    /// <summary>The paid plugins an account holds, and those it holds licensed, as one set of "id" and "id:licensed".</summary>
    public static IReadOnlySet<string> PaidHeld(Manifest.Manifest? manifest, IReadOnlySet<string> owned, IReadOnlySet<string>? licensed)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // Without the list of tools yet, what is paid is not known: then everything held counts.
        foreach (var id in owned) if (manifest is null || manifest.Plugin(id) is { IsPaid: true }) set.Add(id);
        foreach (var id in licensed ?? Enumerable.Empty<string>()) set.Add(id + LicensedMark);
        return set;
    }

    /// <summary>
    /// A paid plugin is held now that was not at the last read for the same account (<see cref="PaidHeld"/>): a purchase or
    /// a gift, so the licence is worth fetching at once. False without a read before.
    /// </summary>
    public static bool Bought(IReadOnlySet<string>? before, IReadOnlySet<string> now) => NewlyHeld(before, now).Count > 0;

    /// <summary>The paid plugins behind <see cref="Bought"/>, by id. Empty without a read before.</summary>
    public static IReadOnlyList<string> NewlyHeld(IReadOnlySet<string>? before, IReadOnlySet<string> now) =>
        before is null ? [] : now.Where(id => !before.Contains(id))
            .Select(id => id.EndsWith(LicensedMark, StringComparison.Ordinal) ? id[..^LicensedMark.Length] : id)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    private const string LicensedMark = ":licensed";

    /// <summary>
    /// What the account holds licensed and the licence on this computer does not list: bought while Kovati Hub was closed,
    /// so there was no read before to compare with. Without a licence for this account that is all of it: the normal check
    /// waits an hour after a refusal (an email not confirmed yet), and by now the account may be let in.
    /// </summary>
    public static IReadOnlyList<string> MissingFromLicence(IReadOnlySet<string>? licensed, Licence.LicencePayload? licence) =>
        licensed is null ? [] : licensed.Where(id => licence?.Product(id) is null).ToList();

    /// <summary>"lite", "trial", or null: the offer's free tier.</summary>
    public static string? TierOf(string id, PlanInputs inputs) => inputs.Offers?.Plugin(id)?.FreeTier;

    /// <summary>The first version a free-tier download may have, when the offer says.</summary>
    public static string? FloorOf(string id, PlanInputs inputs) => inputs.Offers?.Plugin(id)?.TierSince;

    public static PaidAccess AccessOf(PluginInfo plugin, PlanInputs inputs)
    {
        if (!plugin.IsPaid) return PaidAccess.Free;
        if (IsLicensed(plugin.Id, inputs)) return PaidAccess.Full;
        if (TierOf(plugin.Id, inputs) is null)
            return inputs.Licensed is null && inputs.Has(plugin.Id) ? PaidAccess.Full
                : inputs.Owned.Contains(plugin.Id) ? PaidAccess.KeepsFree : PaidAccess.NotOwned;
        return FreeTierBuild(plugin, inputs) is not null ? PaidAccess.FreeTier : PaidAccess.NeedsLicence;
    }

    /// <summary>The build this account may install on this engine and channel, or null when it may install none.</summary>
    public static VersionInfo? BuildFor(PluginInfo plugin, PlanInputs inputs) => AccessOf(plugin, inputs) switch
    {
        PaidAccess.Free or PaidAccess.Full => plugin.Latest(inputs.Engine, inputs.Channel),
        PaidAccess.FreeTier => FreeTierBuild(plugin, inputs),
        PaidAccess.KeepsFree => FreeBuild(plugin, inputs),
        _ => null,
    };

    /// <summary>
    /// The last version for this engine and channel from when a now paid plugin was free. The list of releases no longer
    /// has it, so it comes from the account service's offer; the download answer brings its size and checksum.
    /// </summary>
    public static VersionInfo? FreeBuild(PluginInfo plugin, PlanInputs inputs) =>
        inputs.Offers?.Plugin(plugin.Id)?.FreeVersions?
            .Where(v => v.Engine == inputs.Engine && (inputs.Channel == Settings.Nightly || (v.Channel ?? Settings.Stable) == Settings.Stable) && Cloud.PlainVersion.Parse(v.Version) is not null)
            .OrderByDescending(v => Cloud.PlainVersion.Parse(v.Version)!.Value)
            .Select(AsBuild)
            .FirstOrDefault();

    /// <summary>
    /// The free version the window chose, for the elevated helper, which only gets "id@version": the list of releases no
    /// longer has it. Null when the offer does not list it.
    /// </summary>
    public static VersionInfo? FreeBuild(string id, string version, string engine, Cloud.AccountCatalogue? offers) =>
        offers?.Plugin(id)?.FreeVersions?.Where(v => v.Version == version && v.Engine == engine).Select(AsBuild).FirstOrDefault();

    private static VersionInfo AsBuild(Cloud.AccountVersion v) =>
        new() { Version = v.Version, Engine = v.Engine, Platform = v.Platform ?? "Win64", Channel = v.Channel ?? Settings.Stable, ReleasedAt = v.ReleasedAt ?? "" };

    /// <summary>
    /// The newer build an installed copy could have, that this account must buy first; null when there is none, or when a
    /// newer build it may have is still waiting.
    /// </summary>
    public static VersionInfo? PurchaseToUpdate(PluginInfo plugin, string installed, PlanInputs inputs) =>
        AccessOf(plugin, inputs) is PaidAccess.NotOwned or PaidAccess.NeedsLicence or PaidAccess.KeepsFree
        && !(BuildFor(plugin, inputs) is { } build && TrackPlanner.IsNewer(build.Version, installed))
        && plugin.Latest(inputs.Engine, inputs.Channel) is { } newest && TrackPlanner.IsNewer(newest.Version, installed) ? newest : null;

    /// <summary>
    /// The installed plugin that <paramref name="plugin"/> needs and that must be bought before it can be updated. The two
    /// belong together: the newest agent access over the free version of its tool may not load, so it waits with it.
    /// </summary>
    public static PluginInfo? WaitsFor(PluginInfo plugin, PlanInputs inputs) =>
        inputs.Manifest.Closure(plugin).FirstOrDefault(d => d.Id != plugin.Id && inputs.Installed.TryGetValue(d.Id, out var have)
                                                            && PurchaseToUpdate(d, have, inputs) is not null);

    /// <summary>Why a newer version is not offered as an update: "0.1.2 was free and stays yours. 0.2.0 is paid."</summary>
    public static string PurchaseLine(string installed, string newest, string? free) =>
        free is not null && free == installed ? $"{free} was free and stays yours. {newest} is paid."
            : $"{newest} is paid. Your {installed} stays as it is.";

    /// <summary>The newest build for this engine and channel that the free tier serves; never one below the floor.</summary>
    public static VersionInfo? FreeTierBuild(PluginInfo plugin, PlanInputs inputs)
    {
        if (inputs.Offers?.Plugin(plugin.Id) is not { FreeTier: not null } offer) return null;
        return plugin.Versions
            .Where(v => v.Engine == inputs.Engine && (inputs.Channel == Settings.Nightly || v.Channel == Settings.Stable))
            .Where(offer.ServesFreeTier)
            .OrderByDescending(v => v.ReleasedAt, StringComparer.Ordinal)
            .FirstOrDefault();
    }

    /// <summary>"Lite" or "trial", for a sentence ("runs as Lite", "installs as a trial").</summary>
    public static string Word(string? tier) => tier == "trial" ? "trial" : "Lite";

    /// <summary>The planner's sentence for a free tier whose builds for this engine are all below its floor.</summary>
    public static string NeedsLicenceLine(string name, string? version, string? tier, string? floor) =>
        version is not null && floor is not null
            ? $"Version {version} of {name} needs a licence. The free {(tier == "trial" ? "trial" : "Lite tier")} starts with {floor}."
            : $"{name} needs a licence.";
}
