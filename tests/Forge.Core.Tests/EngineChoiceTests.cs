using Forge.Core.Catalogue;
using Forge.Core.Engines;
using Forge.Core.Installs;
using Forge.Core.Manifest;
using Xunit;

namespace Forge.Core.Tests;

/// <summary>
/// A machine with a newer Unreal Engine than the plugins are built for: which engine Kovati Hub opens on and `forge` uses,
/// what a person's own choice does to that, and what is said about a plugin there. From Hub 0.4.5 (027d6ce, e7928ee).
/// </summary>
public class EngineChoiceTests
{
    private static readonly EngineInstall Ue59 = new("5.9", "5.9.0", @"C:\UE_5.9", true);
    private static readonly EngineInstall Ue58 = new("5.8", "5.8.4", @"C:\UE_5.8", true);
    private static readonly EngineInstall Ue57 = new("5.7", "5.7.4", @"C:\UE_5.7", true);

    private static VersionInfo Build(string engine, string channel = "stable") =>
        new() { Version = "1.0.0", Engine = engine, Channel = channel, ReleasedAt = "2026-12-01T10:00:00Z" };

    private static Manifest.Manifest Manifest(params VersionInfo[] builds) =>
        new() { Plugins = [new PluginInfo { Id = "Unreleased" }, new PluginInfo { Id = "SurfaceForge", Versions = [.. builds] }] };

    private static PluginInfo Surface(params VersionInfo[] builds) => Manifest(builds).Plugin("SurfaceForge")!;

    // ── which engine ─────────────────────────────────────────────────────

    [Fact]
    public void The_newest_engine_with_builds_opens()
    {
        Assert.Equal(Ue58, EngineChoice.Default([Ue59, Ue58, Ue57], Manifest(Build("5.8"), Build("5.7")), "stable"));
        Assert.Equal(Ue59, EngineChoice.Default([Ue59, Ue58], Manifest(Build("5.8"), Build("5.9")), "stable"));
    }

    [Fact]
    public void Without_a_build_for_any_installed_engine_the_newest_opens()
    {
        Assert.Equal(Ue59, EngineChoice.Default([Ue59, Ue57], Manifest(Build("5.8")), "stable"));
        Assert.Equal(Ue59, EngineChoice.Default([Ue59], Manifest(), "stable"));
        Assert.Null(EngineChoice.Default([], Manifest(Build("5.8")), "stable"));
    }

    [Fact]
    public void A_nightly_build_counts_on_the_nightly_channel_only()
    {
        var m = Manifest(Build("5.8"), Build("5.9", "nightly"));
        Assert.Equal(Ue58, EngineChoice.Default([Ue59, Ue58], m, "stable"));
        Assert.Equal(Ue59, EngineChoice.Default([Ue59, Ue58], m, "nightly"));
        Assert.Equal(["5.8"], EngineChoice.BuiltFor(m.Plugin("SurfaceForge")!, "stable"));
        Assert.Equal(["5.8", "5.9"], EngineChoice.BuiltFor(m.Plugin("SurfaceForge")!, "nightly"));
    }

    // ── the window: chosen once, and never over a person's choice ────────

    [Fact]
    public void The_first_list_of_tools_moves_the_window_once()
    {
        var opening = new OpeningEngine();
        Assert.Null(opening.Choose([Ue59, Ue58], null, "stable", Ue59)); // no list yet: nothing is settled by that
        Assert.False(opening.Settled);
        Assert.Equal(Ue58, opening.Choose([Ue59, Ue58], Manifest(Build("5.8")), "stable", Ue59));

        // A 5.9 build that comes out while the window is open does not move it.
        Assert.Null(opening.Choose([Ue59, Ue58], Manifest(Build("5.8"), Build("5.9")), "stable", Ue58));
    }

    [Fact]
    public void An_engine_that_has_builds_stays_where_it_is() =>
        Assert.Null(new OpeningEngine().Choose([Ue58, Ue57], Manifest(Build("5.8")), "stable", Ue58));

    [Fact]
    public void An_engine_named_remembered_or_picked_is_never_overridden()
    {
        var named = new OpeningEngine();
        named.Settle(); // --engine, or the target remembered from last time
        Assert.Null(named.Choose([Ue59, Ue58], Manifest(Build("5.8")), "stable", Ue59));

        var picked = new OpeningEngine();
        picked.Changed(); // a person changed it while the list was loading
        Assert.Null(picked.Choose([Ue59, Ue58], Manifest(Build("5.8")), "stable", Ue59));
    }

    [Fact]
    public void The_Hubs_own_change_is_not_a_choice()
    {
        var opening = new OpeningEngine();
        opening.Do(() =>
        {
            opening.Changed();
            Assert.True(opening.ByHub); // so it is not remembered
            opening.Do(opening.Changed);
            Assert.True(opening.ByHub); // still inside the outer one
        });
        Assert.False(opening.ByHub);
        Assert.False(opening.Settled);

        // A change that fails leaves nothing behind: the next one is a person's again.
        Assert.Throws<InvalidOperationException>(() => opening.Do(() => throw new InvalidOperationException()));
        Assert.False(opening.ByHub);
        opening.Changed();
        Assert.True(opening.Settled);
    }

    [Fact]
    public void Changing_the_channel_moves_only_an_engine_the_Hub_chose_itself()
    {
        var m = Manifest(Build("5.8"), Build("5.9", "nightly"));
        var own = new OpeningEngine();
        Assert.Null(own.Choose([Ue59, Ue58], m, "nightly", Ue59)); // opened on 5.9 for its nightly build
        Assert.Equal(Ue58, own.ChooseForChannel([Ue59, Ue58], m, "stable", Ue59));
        Assert.Null(own.ChooseForChannel([Ue59, Ue58], m, "stable", Ue58)); // has builds: stays
        Assert.Null(own.ChooseForChannel([Ue59], m, "stable", Ue59));       // nothing better here
        Assert.Null(own.ChooseForChannel([Ue59, Ue57], m, "stable", Ue57)); // nor is an engine without builds

        own.Changed(); // from now on it is a person's choice
        Assert.Null(own.ChooseForChannel([Ue59, Ue58], m, "stable", Ue59));

        Assert.Null(new OpeningEngine().ChooseForChannel([Ue59, Ue58], m, "stable", Ue59)); // still opening: Choose does it
    }

    // ── the command line ─────────────────────────────────────────────────

    [Fact]
    public void Forge_takes_the_same_engine_and_says_when_it_passed_over_a_newer_one()
    {
        var (engine, note) = EngineChoice.ForCommandLine([Ue59, Ue58], Manifest(Build("5.8")), "stable");
        Assert.Equal(Ue58, engine);
        Assert.Equal("There are no Kovati builds for UE 5.9 yet, so this uses UE 5.8.4. Name another engine with --engine.", note);

        Assert.Equal((Ue58, null), EngineChoice.ForCommandLine([Ue58, Ue57], Manifest(Build("5.8")), "stable"));
        Assert.Equal((Ue59, null), EngineChoice.ForCommandLine([Ue59, Ue57], Manifest(Build("5.8")), "stable")); // no builds for either
        Assert.Equal((Ue59, null), EngineChoice.ForCommandLine([Ue59, Ue58], null, "stable"));                   // no list of tools on disk
        Assert.Equal((null, null), EngineChoice.ForCommandLine([], Manifest(Build("5.8")), "stable"));
    }

    [Fact]
    public void Uninstall_names_the_engine_it_looked_at_and_the_one_that_has_the_plugin()
    {
        var on58 = InstallTarget.Engine(Ue58);
        InstalledPlugin At(EngineInstall e, string kind = "engine") => new() { Plugin = "MotionForge", Engine = e.Version, TargetKind = kind, TargetRoot = kind == "engine" ? e.PluginRoot : @"C:\P\Plugins\AutomationForge" };
        Assert.Equal("not installed in UE 5.8.4: motionforge; it is installed in UE 5.9 (use --engine 5.9)", EngineChoice.NotInstalledLine("motionforge", on58, [At(Ue59)]));
        Assert.Equal("not installed in UE 5.8.4: MotionForge", EngineChoice.NotInstalledLine("MotionForge", on58, []));
        Assert.Equal("not installed in UE 5.8.4: SkinForge", EngineChoice.NotInstalledLine("SkinForge", on58, [At(Ue59), At(Ue58)]));
        Assert.Equal("not installed in UE 5.8.4: MotionForge", EngineChoice.NotInstalledLine("MotionForge", on58, [At(Ue58, "project")]));
    }

    // ── what is said ─────────────────────────────────────────────────────

    [Fact]
    public void Engines_are_ordered_as_versions_not_as_text() =>
        Assert.Equal(["5.8", "5.9", "5.10"], EngineChoice.BuiltFor(Surface(Build("5.10"), Build("5.9"), Build("5.8"), Build("5.8")), "stable"));

    [Fact]
    public void A_plugin_without_a_build_says_which_engine_has_one()
    {
        var elsewhere = Surface(Build("5.8"));
        var built = EngineChoice.BuiltFor(elsewhere, "stable");
        Assert.Equal("built for Unreal Engine 5.8", EngineChoice.NoBuildLine(built));
        Assert.Equal("not built for Unreal Engine 5.9 yet", EngineChoice.NoBuildStatus("5.9", built));
        Assert.Equal("UE 5.8 only", EngineChoice.ListColumn(elsewhere, "5.9", "stable"));
        Assert.Equal("1.0.0", EngineChoice.ListColumn(elsewhere, "5.8", "stable"));
        Assert.Equal("skipped: SurfaceForge has no stable release for UE 5.9; it is built for UE 5.8", EngineChoice.SkippedLine(elsewhere, "5.9", "stable"));
        Assert.Equal("UE 5.8, 5.10 only", EngineChoice.ListColumn(Surface(Build("5.10"), Build("5.8")), Ue59.Version, "stable"));
    }

    [Fact]
    public void A_plugin_never_released_says_so()
    {
        var never = Surface();
        Assert.Equal("no release yet", EngineChoice.NoBuildLine([]));
        Assert.Equal("not released", EngineChoice.NoBuildStatus("5.9", []));
        Assert.Equal("no release yet", EngineChoice.ListColumn(never, "5.9", "stable"));
        Assert.Equal("skipped: SurfaceForge has no stable release for UE 5.9", EngineChoice.SkippedLine(never, "5.9", "stable"));
    }
}
