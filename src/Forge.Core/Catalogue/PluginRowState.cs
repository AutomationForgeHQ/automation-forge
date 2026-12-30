using Forge.Core.Licence;
using Forge.Core.Manifest;

namespace Forge.Core.Catalogue;

/// <summary>What a row's main button does.</summary>
public enum RowAction { None, SignIn, Buy, Install }

/// <summary>
/// The words and the main action of one plugin row in the 0.4.x Hub, as a pure function of what the row knows, so the
/// labels can be tested without a window. A free plugin, and a paid one without a free tier, read exactly as in 0.4.4.
/// A paid plugin with a live free tier that the account does not hold licensed reads "Install Lite", with "Buy Full"
/// beside it.
/// </summary>
public sealed record PluginRowState
{
    /// <summary>The build the row offers: the newest, or a free tier's newest free-tier build. Null: nothing released.</summary>
    public VersionInfo? Offered { get; init; }
    public string? InstalledVersion { get; init; }
    public bool SignedIn { get; init; }
    public bool IsPaid { get; init; }
    /// <summary>The account holds it (any route, a preview claim included).</summary>
    public bool Owned { get; init; }
    public PaidAccess Access { get; init; } = PaidAccess.Free;
    /// <summary>"lite" or "trial" when the offer has a free tier; null otherwise.</summary>
    public string? Tier { get; init; }
    /// <summary>The sentence for a build below the free tier's floor (<see cref="PaidAccess.NeedsLicence"/>).</summary>
    public string? NeedsLicenceLine { get; init; }
    /// <summary>The newest build there is, whether this account may have it or not.</summary>
    public string? NewestVersion { get; init; }
    /// <summary>The newer build this installed copy could have, that must be bought first (<see cref="FreeTiers.PurchaseToUpdate"/>).</summary>
    public string? PaidUpdate { get; init; }
    /// <summary>The version this account keeps from when the plugin was free (<see cref="PaidAccess.KeepsFree"/>).</summary>
    public string? FreeVersion { get; init; }
    /// <summary>An installed plugin this one needs, which must be bought before both can be updated (<see cref="FreeTiers.WaitsFor"/>).</summary>
    public string? WaitsFor { get; init; }
    /// <summary>The licence's standing for this plugin, when it is paid.</summary>
    public ProductLicence? Licence { get; init; }

    /// <summary>The selected engine's version, and the engines this plugin has a build for on the channel.</summary>
    public string Engine { get; init; } = "";
    public IReadOnlyList<string> BuiltFor { get; init; } = [];

    public bool Released => Offered is not null;
    /// <summary>Published, but not for the selected engine.</summary>
    public bool OtherEngineOnly => !Released && BuiltFor.Count > 0;
    /// <summary>What stands in for a version when this engine has no build.</summary>
    public string NoBuildLine => OtherEngineOnly ? $"available for UE {string.Join(", ", BuiltFor)}" : "no release yet";
    public bool Installed => InstalledVersion is not null;
    public bool IsFreeTier => Access == PaidAccess.FreeTier;
    public bool TierLive => Tier is not null;
    private string Word => FreeTiers.Word(Tier);

    /// <summary>Paid, and nothing this account may install without buying it.</summary>
    public bool NeedsPurchase => IsPaid && (Access is PaidAccess.NotOwned or PaidAccess.NeedsLicence
                                            || Access == PaidAccess.KeepsFree && (Installed ? !FreeIsNewer : FreeVersion is null));

    /// <summary>Added while it was free and paid now, with the free version to install or update to.</summary>
    private bool OffersFree => Access == PaidAccess.KeepsFree && !NeedsPurchase;
    private bool FreeIsNewer => FreeVersion is { } f && InstalledVersion is { } have
                                && (!SemVer.TryParse(have, out var h) || !SemVer.TryParse(f, out var v) || v > h);

    /// <summary>
    /// There is a newer version, and it has to be bought: the button says "Purchase to update" and opens the store, and the
    /// row is no part of "Update all" or of the number of updates.
    /// </summary>
    public bool PurchaseToUpdate => SignedIn && Installed && (PaidUpdate is not null && NeedsPurchase || WaitsFor is not null && IsUpdate);

    /// <summary>
    /// A different build is offered. A free tier only ever moves forward: a copy newer than its newest free-tier build
    /// (installed while licensed) is not "updated" down to it.
    /// </summary>
    public bool HasUpdate => IsUpdate && !PurchaseToUpdate && !(SignedIn && NeedsPurchase);

    private bool IsUpdate =>
        Installed && Released && InstalledVersion != Offered!.Version
        && (!IsFreeTier || !SemVer.TryParse(InstalledVersion, out var have) || !SemVer.TryParse(Offered.Version, out var offer) || offer > have);

    public string Status =>
        OtherEngineOnly ? $"not yet for UE {Engine}"
        : !Released ? "not released"
        : !SignedIn ? "sign in to install"
        : PurchaseToUpdate ? "newer version is paid"
        : Access == PaidAccess.NeedsLicence ? "paid · needs a licence"
        : Access == PaidAccess.KeepsFree && NeedsPurchase ? (Installed ? "installed · newer versions are paid" : "paid")
        : OffersFree && !Installed ? "paid now · the free version is yours"
        : NeedsPurchase ? "paid · not on your account"
        : IsFreeTier ? (!Installed ? $"paid · free {(Tier == "trial" ? "trial" : "Lite tier")}" : HasUpdate ? $"{Word} · update available" : $"{Word} · up to date")
        : !Installed ? (Owned ? "on your account" : "not installed")
        : HasUpdate ? "update available"
        : "up to date";

    public string ActionLabel =>
        !Released ? "—"
        : !SignedIn ? "Sign in"
        : PurchaseToUpdate ? "Purchase to update"
        : NeedsPurchase ? (TierLive ? "Buy Full" : "Buy")
        : IsFreeTier ? (!Installed ? $"Install {Word}" : HasUpdate ? "Update" : "Installed")
        : !Installed ? (Owned ? "Install" : "Add & install")
        : HasUpdate ? "Update"
        : "Installed";

    public RowAction Action =>
        !Released ? RowAction.None
        : !SignedIn ? RowAction.SignIn
        : NeedsPurchase || PurchaseToUpdate ? RowAction.Buy
        : RowAction.Install;

    public bool CanAct => Released && (!SignedIn || NeedsPurchase || PurchaseToUpdate || !Installed || HasUpdate);

    /// <summary>"Buy Full" beside the main button: a free-tier row, where the main button installs Lite, or "Buy" beside a free version.</summary>
    public bool CanBuyFull => Released && SignedIn && (IsFreeTier || OffersFree);
    public string BuyLabel => IsFreeTier ? "Buy Full" : "Buy";
    public string BuyTip => IsFreeTier ? "Buy the full tool on the web. This copy becomes Full with no reinstall." : $"Buy it on the web, then update to {NewestVersion}.";

    /// <summary>Why the newer version is not offered as an update, in one line under the row. Empty when that is not the case.</summary>
    public string PurchaseLine
    {
        get
        {
            if (!SignedIn) return "";
            if (WaitsFor is not null && PurchaseToUpdate && PaidUpdate is null) return $"The update needs the newest {WaitsFor}, which is paid.";
            if (Access == PaidAccess.KeepsFree)
                return !Installed ? (FreeVersion is null ? "" : $"{FreeVersion} was free and stays yours. {NewestVersion} is paid.")
                    : FreeVersion is not null && (InstalledVersion == FreeVersion || FreeIsNewer) ? $"{FreeVersion} was free and stays yours. {NewestVersion} is paid."
                    : PaidUpdate is not null ? $"{PaidUpdate} is paid. Your {InstalledVersion} stays as it is." : "";
            return PurchaseToUpdate ? $"{PaidUpdate} is paid. Your {InstalledVersion} stays as it is." : "";
        }
    }

    /// <summary>The tooltip on the status: the account service's sentence when every build is below the floor.</summary>
    public string? StatusTip => Access == PaidAccess.NeedsLicence ? NeedsLicenceLine : null;

    /// <summary>
    /// The licence line, in Kovati Hub's words (<see cref="LicenceWords.Line"/>): "Licensed · bought 20 Nov 2026",
    /// "Not licensed: this runs as Lite", "Offline, 5 days left", and so on. Empty for a free plugin, and for a paid one
    /// with nothing to say. "Sign in to get Full back" only for a copy that is installed here.
    /// </summary>
    public string LicenceLine
    {
        get
        {
            if (PurchaseLine is { Length: > 0 } purchase) return purchase;
            if (!IsPaid || Licence is not { } l) return "";
            if (l.Standing == LicenceStanding.SignedOut && !Installed) return "";
            // Every build for this engine is below the free tier's floor and none is here: nothing "runs as Lite".
            if (Access == PaidAccess.NeedsLicence && !Installed && !l.CountsAsLicensed) return "";
            return LicenceWords.Line(l, TierLive, Tier == "trial");
        }
    }

    /// <summary>
    /// "Restore licence" beside the line: signed in, a paid plugin with a live free tier, not counted as licensed right
    /// now. It asks Kovati for the licence at once (the same as Refresh), for a purchase the licence does not show yet.
    /// </summary>
    public bool CanRestoreLicence =>
        SignedIn && IsPaid && TierLive && Licence is { Standing: not (LicenceStanding.Licensed or LicenceStanding.SignedOut) };
}
