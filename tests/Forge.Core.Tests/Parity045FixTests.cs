using Forge.Core.Catalogue;
using Forge.Core.Licence;
using Forge.Licence.Testing;
using Xunit;

namespace Forge.Core.Tests;

/// <summary>
/// What Hub 0.4.5 has for licences and paid plugins, carried into the beta: the licence on disk counts offline
/// (FreeTiers.LicensedNow, 396cdc2), when a licence line shows, when buying is what is missing, what a Lite copy updates
/// to, and a purchase seen on the account. Ported from 0.4.5's FreeTierTests and PluginRowStateTests.
/// </summary>
public class Parity045FixTests
{
    private const string Uid = "0123456789abcdef0123456789abcdef";

    [Fact]
    public void Offline_in_the_grace_days_a_bought_copy_is_not_offered_as_Lite()
    {
        // 25 days since the last refresh, the account service unreachable (GET me failed: nothing known held, `licensed`
        // unknown). The licence still counts, so the row is Full, not "Lite" with "Buy Full".
        var dir = Directory.CreateTempSubdirectory("forge-parity-");
        try
        {
            var key = TestLicenceKey.Generate("dev1");
            var store = new LicenceStore(dir.FullName, key.Ring(), isDefaultDataDir: false);
            var now = DateTimeOffset.UtcNow;
            Assert.Equal(LicenceSave.Stored, store.Offer(key.Envelope(LicencePayload.SubjectFor(Uid), now.AddDays(-25),
                new Dictionary<string, (string, string, int)> { ["TerrainForge"] = ("bought", "2026-11-20", 1) }), Uid, out _));
            var snap = new LicenceSnapshot(store.Load(), store.LoadCheck(), Uid, now);
            Assert.Equal(LicenceStanding.OfflineGrace, snap.For("TerrainForge").Standing);

            var licensed = FreeTiers.LicensedNow(null, snap, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
            var inputs = FreeTierParityInputs.Released(owned: [], licensed: licensed);
            Assert.Equal(PaidAccess.Full, FreeTiers.AccessOf(inputs.Manifest.Plugin("TerrainForge")!, inputs));

            // Beside what the account is known to hold.
            var withOwned = FreeTiers.LicensedNow(null, snap, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "MeshForgeGarment" })!;
            Assert.Contains("TerrainForge", withOwned);
            Assert.Contains("MeshForgeGarment", withOwned);

            // Past the 30 days it no longer counts: Lite again, as the plugin itself will run.
            var late = new LicenceSnapshot(store.Load(), store.LoadCheck(), Uid, now.AddDays(6));
            Assert.Null(FreeTiers.LicensedNow(null, late, new HashSet<string>()));
            var lateInputs = FreeTierParityInputs.Released(owned: [], licensed: new HashSet<string>());
            Assert.Equal(PaidAccess.FreeTier, FreeTiers.AccessOf(lateInputs.Manifest.Plugin("TerrainForge")!, lateInputs));

            // The account answered: its `licensed` plus what the licence lists; an expired licence adds nothing.
            Assert.Contains("TerrainForge", FreeTiers.LicensedNow(new HashSet<string>(), snap)!);
            Assert.DoesNotContain("TerrainForge", FreeTiers.LicensedNow(new HashSet<string>(), late)!);
            Assert.Null(FreeTiers.LicensedNow(null, null));
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void Below_the_floor_and_not_installed_no_line_says_it_runs_as_Lite()
    {
        var dir = Directory.CreateTempSubdirectory("forge-parity-");
        try
        {
            var key = TestLicenceKey.Generate("dev1");
            var store = new LicenceStore(dir.FullName, key.Ring(), isDefaultDataDir: false);
            var now = DateTimeOffset.UtcNow;
            Assert.Equal(LicenceSave.Stored, store.Offer(key.Envelope(LicencePayload.SubjectFor(Uid), now.AddDays(-1)), Uid, out _));
            var l = new LicenceSnapshot(store.Load(), store.LoadCheck(), Uid, now).For("TerrainForge", 0);
            Assert.Equal(LicenceStanding.NotLicensed, l.Standing);

            var notHere = FreeTierParityInputs.BelowFloor();
            var access = FreeTiers.AccessOf(notHere.Manifest.Plugin("TerrainForge")!, notHere);
            Assert.Equal(PaidAccess.NeedsLicence, access);
            Assert.False(FreeTiers.ShowsLicenceLine(access, installed: false, l));

            // A copy installed here (an older build bought before) still says where its licence stands.
            var here = FreeTierParityInputs.BelowFloor(installed: new Dictionary<string, string> { ["TerrainForge"] = "0.1.0" });
            var hereAccess = FreeTiers.AccessOf(here.Manifest.Plugin("TerrainForge")!, here);
            Assert.True(FreeTiers.ShowsLicenceLine(hereAccess, installed: true, l));
            Assert.Equal("Not licensed: this runs as Lite", LicenceWords.Line(l, limitedTierLive: true));

            // A Lite build exists: the line shows, as before.
            var lite = FreeTierParityInputs.Released(owned: [], licensed: new HashSet<string>());
            Assert.True(FreeTiers.ShowsLicenceLine(FreeTiers.AccessOf(lite.Manifest.Plugin("TerrainForge")!, lite), installed: false, l));
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void Signed_out_only_a_copy_installed_here_asks_to_sign_in_to_get_Full_back()
    {
        var l = LicenceRules.Evaluate(null, null, "TerrainForge", DateTimeOffset.UtcNow);
        Assert.Equal("Sign in to get Full back", LicenceWords.Line(l, limitedTierLive: true));
        Assert.False(FreeTiers.ShowsLicenceLine(PaidAccess.FreeTier, installed: false, l)); // a tool this person never had
        Assert.True(FreeTiers.ShowsLicenceLine(PaidAccess.FreeTier, installed: true, l));
    }

    [Fact]
    public void A_plugin_without_a_build_for_the_engine_is_not_a_matter_of_buying()
    {
        // Below the floor on 5.8, and not on the account: buying is what helps.
        var at58 = FreeTierParityInputs.BelowFloor();
        var tf = at58.Manifest.Plugin("TerrainForge")!;
        Assert.True(FreeTiers.NeedsBuying(tf, at58));

        // On 5.9 the same rules still say NeedsLicence, but there is nothing there to buy it for.
        var at59 = at58 with { Engine = "5.9" };
        Assert.Equal(PaidAccess.NeedsLicence, FreeTiers.AccessOf(tf, at59));
        Assert.False(FreeTiers.NeedsBuying(tf, at59));

        // A paid plugin without a free tier: the same.
        var noTier = at58 with { Offers = null };
        Assert.Equal(PaidAccess.NotOwned, FreeTiers.AccessOf(tf, noTier));
        Assert.True(FreeTiers.NeedsBuying(tf, noTier));
        Assert.False(FreeTiers.NeedsBuying(tf, noTier with { Engine = "5.9" }));

        // Lite installs, licensed, free: nothing to buy.
        var lite = FreeTierParityInputs.Released(licensed: new HashSet<string>());
        Assert.False(FreeTiers.NeedsBuying(lite.Manifest.Plugin("TerrainForge")!, lite));
        Assert.False(FreeTiers.NeedsBuying(tf, at58 with { Licensed = new HashSet<string> { "TerrainForge" } }));
        Assert.False(FreeTiers.NeedsBuying(at58.Manifest.Plugin("MotionForge")!, at58));
    }

    [Fact]
    public void A_Lite_copy_is_never_updated_to_an_older_build()
    {
        Assert.False(FreeTiers.OffersUpdate("0.3.0", "0.2.0", freeTier: true));
        Assert.True(FreeTiers.OffersUpdate("0.2.0", "0.3.0", freeTier: true));
        Assert.False(FreeTiers.OffersUpdate("0.2.0", "0.2.0", freeTier: true));
        // Everything else follows its channel, as before: stable after a nightly is offered.
        Assert.True(FreeTiers.OffersUpdate("0.3.0-nightly.1", "0.2.0", freeTier: false));
        Assert.False(FreeTiers.OffersUpdate(null, "0.2.0", freeTier: true));
        Assert.False(FreeTiers.OffersUpdate("0.2.0", null, freeTier: false));
    }

    [Fact]
    public void A_paid_plugin_that_appears_on_the_account_is_a_purchase()
    {
        var m = Fixtures.Manifest();
        static HashSet<string> Ids(params string[] ids) => new(ids, StringComparer.OrdinalIgnoreCase);
        var none = FreeTiers.PaidHeld(m, Ids("MotionForge"), Ids());

        Assert.True(FreeTiers.Bought(none, FreeTiers.PaidHeld(m, Ids("MotionForge", "TerrainForge"), Ids("TerrainForge"))));
        // Held by a preview claim before, bought now: only `licensed` changes.
        Assert.True(FreeTiers.Bought(FreeTiers.PaidHeld(m, Ids("TerrainForge"), Ids()), FreeTiers.PaidHeld(m, Ids("TerrainForge"), Ids("TerrainForge"))));

        // A free tool, nothing new, or something gone (a refund) is not; nor is the first read, or the first after a failed one.
        Assert.False(FreeTiers.Bought(none, FreeTiers.PaidHeld(m, Ids("MotionForge", "MontageForge"), Ids())));
        Assert.False(FreeTiers.Bought(none, none));
        Assert.False(FreeTiers.Bought(FreeTiers.PaidHeld(m, Ids("TerrainForge"), Ids("TerrainForge")), none));
        Assert.False(FreeTiers.Bought(null, FreeTiers.PaidHeld(m, Ids("TerrainForge"), Ids("TerrainForge"))));
    }

    [Fact]
    public void Asked_too_often_is_not_called_unreachable()
    {
        Assert.Equal("Kovati was asked too often for the licence. Try again later; your licence keeps working.", LicenceWords.RefreshLine(LicenceFetchOutcome.RateLimited));
        Assert.Equal("Could not reach Kovati. Your licence keeps working.", LicenceWords.RefreshLine(LicenceFetchOutcome.Offline));
        Assert.Equal("Licence refreshed.", LicenceWords.RefreshLine(LicenceFetchOutcome.Unchanged));
    }
}
