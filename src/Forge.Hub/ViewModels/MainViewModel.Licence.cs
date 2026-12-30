using System.Globalization;
using Avalonia.Threading;
using Forge.Core;
using Forge.Core.Catalogue;
using Forge.Core.Cloud;
using Forge.Core.Installs;
using Forge.Core.Licence;
using Forge.Core.Manifest;

namespace Forge.Hub.ViewModels;

/// <summary>
/// The signed licence and the free tier of a paid plugin, as in Kovati Hub 0.5.0-beta.7 (its MainViewModel.Licence.cs),
/// cut down to what the 0.4.x window has: one line per paid plugin and its Install Lite / Buy Full buttons.
///
/// The licence (%LOCALAPPDATA%\AutomationForge\licence.json, shared with Kovati Hub) is fetched at sign-in, at start and
/// from the tray's watcher once the last good fetch is 20 hours old, and always on Refresh, the tray's "Check for
/// updates now", Settings' "Check now", Restore licence, and right after a purchase shows up on the account.
/// </summary>
public partial class MainViewModel
{
    private LicenceService? _licence;
    private LicenceSnapshot? _licenceSnapshot;
    private string? _licenceStamp;

    /// <summary>GET me `licensed`: the paid plugins held by a licensed route. Null when the account service did not say.</summary>
    private IReadOnlySet<string>? _licensed;

    /// <summary>GET catalogue: each paid plugin's free tier and which builds it serves. Null until read (kept a day).</summary>
    private AccountCatalogue? _offers;

    /// <summary>The account these holdings were read for, so a purchase is told apart from a first read.</summary>
    private string? _heldFor;

    /// <summary>The service over this window's sign-in.</summary>
    internal LicenceService Licence => _licence ??= CreateLicenceService();

    private LicenceService CreateLicenceService()
    {
        var service = new LicenceService(_http, () => _entitlements.Account, (_, ct) => _entitlements.IdTokenAsync(ct), signInStored: () => AuthState.Exists);
        service.Changed += () => Dispatcher.UIThread.Post(LicenceChanged);
        return service;
    }

    /// <summary>
    /// The licence as last read from disk. Read again when it changes here, when the watcher says so, and when the file's
    /// time differs from the one read (Kovati Hub or `forge licence refresh`, run by a plugin, wrote it meanwhile).
    /// </summary>
    public LicenceSnapshot LicenceSnapshot
    {
        get
        {
            var stamp = FileStamp(Licence.Store.FilePath) + "|" + FileStamp(Licence.Store.CheckPath);
            if (_licenceSnapshot is null || stamp != _licenceStamp)
            {
                _licenceSnapshot = Licence.Snapshot();
                _licenceStamp = stamp;
            }
            return _licenceSnapshot;
        }
    }

    private static string FileStamp(string path)
    {
        try { return File.Exists(path) ? File.GetLastWriteTimeUtc(path).Ticks.ToString(CultureInfo.InvariantCulture) : "-"; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return "?"; }
    }

    /// <summary>licence.json changed (here, or from the tray's watcher): read it again and redraw the rows.</summary>
    public void LicenceChanged()
    {
        _licenceSnapshot = null;
        // A purchase the licence now lists makes a Lite install Full, with no reinstall.
        Rebuild();
    }

    /// <summary>
    /// Fetch the licence. <paramref name="force"/> for sign-in, Refresh, Check now, Restore licence and a purchase;
    /// otherwise the 20-hour rule. Offline or refused for now: nothing is said unless the person asked.
    /// </summary>
    internal async Task<LicenceFetchOutcome> RefreshLicenceAsync(bool force, bool say = false)
    {
        if (!_entitlements.IsSignedIn) return LicenceFetchOutcome.NotSignedIn;
        var fetch = _licenceFetch = FetchLicenceAsync(force);
        var outcome = await fetch;
        _licenceSnapshot = null;
        Rebuild();
        if (say) Say(outcome switch
        {
            LicenceFetchOutcome.Updated or LicenceFetchOutcome.Unchanged => "Licence refreshed.",
            LicenceFetchOutcome.Off => "Licences are not switched on at Kovati yet. Nothing changed.",
            LicenceFetchOutcome.Refused => "Kovati did not accept this sign-in. Sign in again.",
            LicenceFetchOutcome.EmailNotConfirmed => Forge.Core.Entitlements.FirebaseEntitlements.ConfirmEmailMessage,
            LicenceFetchOutcome.NotSignedIn => "Sign in to get your licence.",
            LicenceFetchOutcome.Invalid => "The licence from Kovati did not check out, so the one on this computer stays.",
            LicenceFetchOutcome.WriteFailed => "The licence file is in use by another program. Try again in a moment.",
            LicenceFetchOutcome.RateLimited => "Kovati was asked too often for the licence. Try again later; your licence keeps working.",
            _ => "Could not reach Kovati. Your licence keeps working.",
        });
        return outcome;
    }

    private async Task<LicenceFetchOutcome> FetchLicenceAsync(bool force)
    {
        try { return await Licence.RefreshAsync(force); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException) { return LicenceFetchOutcome.Offline; }
    }

    /// <summary>The licence fetch this window started last, so a purchase waits for one under way instead of asking twice.</summary>
    private Task<LicenceFetchOutcome>? _licenceFetch;

    /// <summary>
    /// Fetch the licence for paid plugins it should list (<paramref name="ids"/>, of the account <paramref name="uid"/>). A
    /// fetch already under way (the one at start or at sign-in) may bring them, or be told no: then it is not asked again.
    /// </summary>
    private async Task FetchLicenceForAsync(string uid, IReadOnlyList<string> ids)
    {
        LicenceFetchOutcome? outcome = null;
        if (_licenceFetch is { IsCompleted: false } running)
        {
            outcome = await running;
            if (_entitlements.Account?.Uid != uid) return;
            _licenceSnapshot = null;
            if (outcome is LicenceFetchOutcome.Updated or LicenceFetchOutcome.Unchanged
                && ids.All(id => LicenceSnapshot.Payload?.Product(id) is not null)) return;
            // No answer, or "not now": the same as asking again would give. Anything else (not due, the email was not confirmed yet): ask.
            if (outcome is not (LicenceFetchOutcome.Offline or LicenceFetchOutcome.ServerError or LicenceFetchOutcome.RateLimited or LicenceFetchOutcome.Off)) outcome = null;
        }
        outcome ??= await RefreshLicenceAsync(force: true);
        // Not answered: the next read asks again. Answered: once is enough, also when the licence still leaves it out.
        if (outcome is LicenceFetchOutcome.Offline or LicenceFetchOutcome.ServerError or LicenceFetchOutcome.RateLimited)
            foreach (var id in ids) _licenceAskedFor.Remove($"{uid}/{id}");
    }

    /// <summary>"Restore licence" on a row: the refresh, always asked, said out loud.</summary>
    internal Task RestoreLicenceAsync() => RefreshLicenceAsync(force: true, say: true);

    /// <summary>
    /// What the account holds and how (GET me `licensed`), and the offers (GET catalogue). <paramref name="asked"/>: the
    /// person pressed Refresh, so the offers are read again rather than from the day's cache. Returns the paid plugins to
    /// fetch the licence for: held now and not at the last read for this account (a purchase or a gift), or held licensed
    /// and not on the licence here (bought while the hub was closed, or no licence here yet; asked once per run). Null when the account signed
    /// out, or another one signed in, while it was asked: then nothing is touched.
    /// </summary>
    private async Task<IReadOnlyList<string>?> LoadHoldingsAsync(string uid, IReadOnlySet<string> owned, bool asked)
    {
        var before = uid == _heldFor ? PaidHeld(_owned, _licensed) : null;
        var licensed = await _entitlements.LicensedAsync();
        var offers = await AccountCatalogue.GetAsync(_http, force: asked);
        _offers = offers ?? _offers; // no account's: kept whoever is signed in now
        if (_entitlements.Account?.Uid != uid) return null;
        _licensed = licensed;
        _heldFor = uid;
        var fetch = FreeTiers.MissingFromLicence(licensed, LicenceSnapshot.Payload).Where(id => _licenceAskedFor.Add($"{uid}/{id}")).ToList();
        if (before is not null) fetch.AddRange(PaidHeld(owned, licensed).Except(before, StringComparer.OrdinalIgnoreCase).Select(PluginOf));
        return fetch.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>"uid/plugin" the licence was fetched for because it did not list it: asked once per run, not on every read.</summary>
    private readonly HashSet<string> _licenceAskedFor = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Read the offers when nobody is signed in (GET catalogue needs no account), so a row can say a free tier exists.</summary>
    private async Task LoadOffersAsync(bool asked) => _offers = await AccountCatalogue.GetAsync(_http, force: asked) ?? _offers;

    /// <summary>The paid plugins the account holds, and those it holds licensed, as one set of "id" and "id:licensed".</summary>
    private HashSet<string> PaidHeld(IReadOnlySet<string> owned, IReadOnlySet<string>? licensed)
    {
        var paid = _manifest?.Plugins.Where(p => p.IsPaid).Select(p => p.Id).ToHashSet(StringComparer.OrdinalIgnoreCase)
                   ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var id in owned) if (paid.Count == 0 || paid.Contains(id)) set.Add(id);
        foreach (var id in licensed ?? Enumerable.Empty<string>()) set.Add(id + LicensedMark);
        return set;
    }

    private const string LicensedMark = ":licensed";
    private static string PluginOf(string held) => held.EndsWith(LicensedMark, StringComparison.Ordinal) ? held[..^LicensedMark.Length] : held;

    /// <summary>What the free-tier rules read for the selected engine.</summary>
    private AccessInputs? Access() => SelectedEngine is null ? null : new AccessInputs
    {
        Engine = SelectedEngine.Version,
        Channel = Channel,
        Owned = _owned,
        Licensed = _entitlements.IsSignedIn ? FreeTiers.LicensedNow(_licensed, LicenceSnapshot, _owned) : null,
        Offers = _offers,
    };

    /// <summary>One row's state: its access, the build it offers, its free tier and its licence.</summary>
    private PluginRowState RowState(PluginInfo p, InstalledPlugin? installed, AccessInputs access)
    {
        var how = FreeTiers.AccessOf(p, access);
        var latest = p.Latest(access.Engine, access.Channel);
        // A row always shows a version when one is published: a build it may not install is offered for Buy, as in 0.4.4.
        var offered = FreeTiers.BuildFor(p, access) ?? latest;
        var tier = p.IsPaid ? FreeTiers.TierOf(p.Id, access) : null;
        int? major = (installed?.Version ?? offered?.Version) is { } v && SemVer.TryParse(v, out var sv) ? sv.Major : null;
        return new PluginRowState
        {
            Offered = offered,
            Engine = access.Engine,
            BuiltFor = EngineChoice.BuiltFor(p, access.Channel),
            InstalledVersion = installed?.Version,
            SignedIn = _entitlements.IsSignedIn,
            IsPaid = p.IsPaid,
            Owned = _owned.Contains(p.Id),
            Access = how,
            Tier = tier,
            NeedsLicenceLine = how == PaidAccess.NeedsLicence
                ? $"{FreeTiers.NeedsLicenceLine(p.Id, latest?.Version, tier, FreeTiers.FloorOf(p.Id, access))} Buy it at {CloudConfig.PluginsUrl}"
                : null,
            NewestVersion = latest?.Version,
            PaidUpdate = installed is null ? null : FreeTiers.PurchaseToUpdate(p, installed.Version, access)?.Version,
            FreeVersion = how == PaidAccess.KeepsFree ? FreeTiers.BuildFor(p, access)?.Version : null,
            WaitsFor = installed is null || _manifest is null || Target is null ? null
                : FreeTiers.WaitsFor(p, _manifest, id => _state.Find(Target, id)?.Version, access)?.Id,
            Licence = p.IsPaid ? LicenceSnapshot.For(p.Id, major) : null,
        };
    }

    /// <summary>
    /// An installed copy this account may not change without buying: it stays as it is, also when another tool brings it along.
    /// Without this, installing a tool that needs it would put the older free version over it, or stop on a refusal.
    /// </summary>
    internal bool StaysAsItIs(PluginInfo plugin) =>
        Access() is { } access && _entitlements.IsSignedIn && Target is not null && _state.Find(Target, plugin.Id) is { } have
        && FreeTiers.AccessOf(plugin, access) is PaidAccess.KeepsFree or PaidAccess.NotOwned && FreeTiers.UpdateFor(plugin, have.Version, access) is null;

    /// <summary>
    /// The build of a plugin this account may install on the selected engine: the newest, or its newest free-tier
    /// build. A build it may not have at all is still asked for, so the account service says why in its own words
    /// (a 403 needs-licence: "Version 0.1.0 of TerrainForge needs a licence. The free Lite tier starts with 0.2.0.").
    /// </summary>
    internal VersionInfo? BuildToInstall(PluginInfo plugin)
    {
        if (SelectedEngine is null) return null;
        return (Access() is { } access ? FreeTiers.BuildFor(plugin, access) : null) ?? plugin.Latest(SelectedEngine.Version, Channel);
    }

    /// <summary>The ids for the elevated helper, each as id@version when the build to install is not the newest (a free tier's).</summary>
    private string[] WithVersions(string[] ids) => _manifest is null || SelectedEngine is null ? ids : ids.Select(id =>
        _manifest.Plugin(id) is { } p && BuildToInstall(p) is { } v && p.Latest(SelectedEngine.Version, Channel) is { } latest && latest.Version != v.Version
            ? $"{id}@{v.Version}" : id).ToArray();
}
