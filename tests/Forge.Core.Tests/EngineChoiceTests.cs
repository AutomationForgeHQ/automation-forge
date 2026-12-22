using Forge.Core.Catalogue;
using Forge.Core.Engines;
using Forge.Core.Manifest;
using Xunit;

namespace Forge.Core.Tests;

/// <summary>A machine with a newer Unreal Engine than the plugins are built for: which engine opens, and what a row says.</summary>
public class EngineChoiceTests
{
    private static readonly EngineInstall Ue59 = new("5.9", "5.9.0", @"C:\UE_5.9", true);
    private static readonly EngineInstall Ue58 = new("5.8", "5.8.4", @"C:\UE_5.8", true);
    private static readonly EngineInstall Ue57 = new("5.7", "5.7.4", @"C:\UE_5.7", true);

    private static VersionInfo Build(string engine, string channel = "stable") =>
        new() { Version = "1.0.0", Engine = engine, Channel = channel, ReleasedAt = "2026-12-01T10:00:00Z" };

    private static Manifest.Manifest Manifest(params VersionInfo[] builds) =>
        new() { Plugins = [new PluginInfo { Id = "Unreleased" }, new PluginInfo { Id = "SurfaceForge", Versions = [.. builds] }] };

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

    [Fact]
    public void Engines_are_ordered_as_versions_not_as_text() =>
        Assert.Equal(["5.8", "5.9", "5.10"], EngineChoice.BuiltFor(Manifest(Build("5.10"), Build("5.9"), Build("5.8"), Build("5.8")).Plugin("SurfaceForge")!, "stable"));

    [Fact]
    public void A_row_without_a_build_says_which_engine_has_one()
    {
        var elsewhere = new PluginRowState { Engine = "5.9", BuiltFor = ["5.8"], SignedIn = true };
        Assert.Equal(("available for UE 5.8", "not yet for UE 5.9", "—", RowAction.None), (elsewhere.NoBuildLine, elsewhere.Status, elsewhere.ActionLabel, elsewhere.Action));
        Assert.False(elsewhere.CanAct);

        var never = new PluginRowState { Engine = "5.9", SignedIn = true };
        Assert.Equal(("no release yet", "not released"), (never.NoBuildLine, never.Status));
    }
}
