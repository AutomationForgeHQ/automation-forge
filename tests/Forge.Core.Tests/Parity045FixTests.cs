using Forge.Core.Catalogue;
using Forge.Core.Licence;
using Forge.Licence.Testing;
using Xunit;

namespace Forge.Core.Tests;

/// <summary>
/// Hub 0.4.5's two licence fixes (396cdc2) carried into the beta: FreeTiers.LicensedNow with the licence on disk counting
/// offline, and FreeTiers.ShowsLicenceLine. Ported from 0.4.5's FreeTierTests and PluginRowStateTests.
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
}
