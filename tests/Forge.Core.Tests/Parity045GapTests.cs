using Forge.Core.Catalogue;
using Forge.Core.Licence;
using Forge.Licence.Testing;
using Xunit;

namespace Forge.Core.Tests;

/// <summary>
/// What 0.5.0-beta.7 did in the two cases Hub 0.4.5 fixed (396cdc2), kept beside the fixes (Parity045FixTests): the Hub's
/// private LicensedNow() returned null when the account service did not answer, and LoadOwnedAsync emptied what the
/// account holds; the CLI passed only LicensedAsync. They document what a user of an older beta sees.
/// </summary>
public class Parity045GapTests
{
    private const string Uid = "0123456789abcdef0123456789abcdef";

    private static (LicenceSnapshot snap, DirectoryInfo dir) Snapshot(int daysSinceRefresh, IDictionary<string, (string, string, int)> products, int nowShiftDays = 0)
    {
        var dir = Directory.CreateTempSubdirectory("forge-parity-");
        var key = TestLicenceKey.Generate("dev1");
        var store = new LicenceStore(dir.FullName, key.Ring(), isDefaultDataDir: false);
        var now = DateTimeOffset.UtcNow;
        Assert.Equal(LicenceSave.Stored, store.Offer(key.Envelope(LicencePayload.SubjectFor(Uid), now.AddDays(-daysSinceRefresh), products), Uid, out _));
        return (new LicenceSnapshot(store.Load(), store.LoadCheck(), Uid, now.AddDays(nowShiftDays)), dir);
    }

    /// <summary>beta.7 MainViewModel.V2.LicensedNow, verbatim in substance.</summary>
    private static IReadOnlySet<string>? Beta7LicensedNow(IReadOnlySet<string>? licensed, LicenceSnapshot snap)
    {
        if (licensed is null) return null;
        var set = new HashSet<string>(licensed, StringComparer.OrdinalIgnoreCase);
        foreach (var id in snap.Payload?.Products.Keys ?? Enumerable.Empty<string>())
            if (snap.For(id).CountsAsLicensed) set.Add(id);
        return set;
    }

    [Fact]
    public void Gap_a_offline_in_grace_a_bought_copy_read_Lite_in_beta7()
    {
        var (snap, dir) = Snapshot(25, new Dictionary<string, (string, string, int)> { ["TerrainForge"] = ("bought", "2026-11-20", 1) });
        try
        {
            Assert.Equal(LicenceStanding.OfflineGrace, snap.For("TerrainForge").Standing);
            Assert.True(snap.For("TerrainForge").CountsAsLicensed);
            // Offline: GET me failed, so _licensed = null and _owned = {} (LoadOwnedAsync's catch).
            var inputs = FreeTierParityInputs.Released(owned: [], licensed: Beta7LicensedNow(null, snap));
            var tf = inputs.Manifest.Plugin("TerrainForge")!;
            // 0.4.5 and beta.8 say Full here. beta.7 said FreeTier: "Lite" with "Buy Full", next to "Offline, 5 days left".
            Assert.Equal(PaidAccess.FreeTier, FreeTiers.AccessOf(tf, inputs));
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void Gap_b_below_the_floor_and_not_installed_beta7_said_runs_as_Lite()
    {
        var (snap, dir) = Snapshot(1, new Dictionary<string, (string, string, int)>());
        try
        {
            var l = snap.For("TerrainForge", 0);
            Assert.Equal(LicenceStanding.NotLicensed, l.Standing);
            // Only 0.1.0 for this engine (below tierSince 0.2.0), nothing installed: the planner says NeedsLicence...
            var inputs = FreeTierParityInputs.BelowFloor(licensed: new HashSet<string>());
            Assert.Equal(PaidAccess.NeedsLicence, FreeTiers.AccessOf(inputs.Manifest.Plugin("TerrainForge")!, inputs));
            // ...and beta.7's LicenceLineOf still called LicenceWords.Line with the tier live: a line 0.4.5 and beta.8 hide.
            Assert.Equal("Not licensed: this runs as Lite", LicenceWords.Line(l, limitedTierLive: true));
        }
        finally { dir.Delete(true); }
    }
}

/// <summary>The FreeTierTests fixture (TerrainForge 0.1.0 below the floor, 0.2.0 the first Lite build), reachable from other test classes.</summary>
internal static class FreeTierParityInputs
{
    internal const string Offers = """
        { "payments": "stripe", "plugins": [
          { "id": "TerrainForge", "name": "TerrainForge", "price": { "amount": 9999, "currency": "usd" }, "forSale": true, "released": true,
            "tier": "lite", "tierSince": "0.2.0", "includedWith": null,
            "versions": [
              { "version": "0.1.0", "engine": "5.8", "platform": "Win64", "channel": "stable", "freeTier": false },
              { "version": "0.2.0", "engine": "5.8", "platform": "Win64", "channel": "stable", "freeTier": true } ] } ] }
        """;

    private static Manifest.VersionInfo Build(string version, string releasedAt) =>
        new() { Version = version, Engine = "5.8", Platform = "Win64", Channel = "stable", ReleasedAt = releasedAt, Size = 9_000_000 };

    private static PlanInputs With(Manifest.VersionInfo[] builds, IEnumerable<string>? owned, IReadOnlySet<string>? licensed, IDictionary<string, string>? installed = null)
    {
        var m = Fixtures.Manifest();
        m.Plugin("TerrainForge")!.Versions = builds.ToList();
        return Fixtures.Inputs(catalogue: Fixtures.Catalogue(), owned: owned, installed: installed) with
        {
            Manifest = m,
            Offers = Cloud.AccountCatalogue.Parse(Offers),
            Licensed = licensed,
            SignedIn = true,
        };
    }

    internal static PlanInputs Released(IEnumerable<string>? owned = null, IReadOnlySet<string>? licensed = null) =>
        With([Build("0.1.0", "2026-10-29T12:09:11Z"), Build("0.2.0", "2026-11-20T10:00:00Z")], owned, licensed);

    internal static PlanInputs BelowFloor(IReadOnlySet<string>? licensed = null, IDictionary<string, string>? installed = null) =>
        With([Build("0.1.0", "2026-10-29T12:09:11Z")], null, licensed ?? new HashSet<string>(), installed);
}
