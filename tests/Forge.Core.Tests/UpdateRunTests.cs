using Forge.Core.Catalogue;
using Forge.Core.Cloud;
using Forge.Core.Installs;
using Forge.Core.Manifest;
using Xunit;

namespace Forge.Core.Tests;

/// <summary>
/// What one update really changes (0.5.0-beta.9). MeshForgeCloud 0.6.0 and MeshForgeToolset 0.3.3 do not load with
/// MeshForge 0.3.4, and the manifest says only "needs MeshForge": so they are never brought up to date apart.
/// The fixture's MeshForge family: MeshForge 0.3.2; Cloud 0.4.0, Toolset 0.3.1 and TRELLIS 0.0.3 (Labs) need it; the TRELLIS
/// toolset 0.0.4 needs TRELLIS.
/// </summary>
public class UpdateRunTests
{
    private static Dictionary<string, string> Behind(params string[] ids)
    {
        var all = new Dictionary<string, string>
        {
            ["MeshForge"] = "0.3.1", ["MeshForgeCloud"] = "0.3.0", ["MeshForgeToolset"] = "0.3.0", ["MeshForgeTrellis"] = "0.0.2", ["MeshForgeTrellisToolset"] = "0.0.3",
            ["MotionForge"] = "0.4.0",
        };
        return ids.ToDictionary(id => id, id => all[id]);
    }

    private static UpdateRun Run(PlanInputs inputs, params string[] asked) => UpdateRun.For(asked, inputs, id => id);

    [Fact]
    public void Updating_one_plugin_updates_what_it_needs_first()
    {
        var run = Run(Fixtures.Inputs(installed: Behind("MeshForgeCloud", "MeshForge", "MotionForge")), "MeshForgeCloud");
        Assert.Equal(["MeshForge", "MeshForgeCloud"], run.Ids); // and MotionForge, which has nothing to do with it, stays
        Assert.Equal("Also updates MeshForge.", run.AlsoLine);
        Assert.Equal(run.AlsoLine, run.Preview);
        var dep = run.Steps[0];
        Assert.Equal(("0.3.1", "0.3.2", false, "MeshForgeCloud"), (dep.From, dep.To, dep.Asked, dep.Because));
        Assert.Empty(run.LeftLines);
    }

    [Fact]
    public void Updating_a_plugin_updates_the_installed_ones_that_need_it()
    {
        var run = Run(Fixtures.Inputs(installed: Behind("MeshForge", "MeshForgeCloud", "MeshForgeToolset")), "MeshForge");
        Assert.Equal(["MeshForge", "MeshForgeCloud", "MeshForgeToolset"], run.Ids);
        Assert.Equal("Also updates MeshForgeCloud and MeshForgeToolset.", run.AlsoLine);
    }

    [Fact]
    public void A_dependency_that_comes_along_brings_the_others_that_need_it()
    {
        // The agent tools were built for the old MeshForge too, and TRELLIS for it, and its toolset for TRELLIS.
        var run = Run(Fixtures.Inputs(installed: Behind("MeshForge", "MeshForgeCloud", "MeshForgeToolset", "MeshForgeTrellis", "MeshForgeTrellisToolset")), "MeshForgeCloud");
        Assert.Equal("MeshForge", run.Ids[0]);
        Assert.Equal(5, run.Steps.Count);
        Assert.True(run.Ids.ToList().IndexOf("MeshForgeTrellis") < run.Ids.ToList().IndexOf("MeshForgeTrellisToolset"));
    }

    [Fact]
    public void Nothing_comes_along_when_it_is_current_already()
    {
        var installed = Behind("MeshForgeCloud", "MeshForgeToolset");
        installed["MeshForge"] = "0.3.2";
        var run = Run(Fixtures.Inputs(installed: installed), "MeshForgeCloud");
        Assert.Equal(["MeshForgeCloud"], run.Ids); // MeshForge did not change, so the toolset has no reason to
        Assert.Equal("", run.Preview);

        installed["MeshForgeCloud"] = "0.4.0";
        Assert.Equal(["MeshForgeCloud"], Run(Fixtures.Inputs(installed: installed), "MeshForgeCloud").Ids); // the install says "current"
    }

    [Fact]
    public void A_current_plugin_still_brings_what_it_needs_when_that_is_older_or_gone()
    {
        // What beta.8 could leave behind: Cloud updated alone.
        var installed = Behind("MeshForge", "MeshForgeToolset");
        installed["MeshForgeCloud"] = "0.4.0";
        Assert.Equal(["MeshForge", "MeshForgeCloud", "MeshForgeToolset"], Run(Fixtures.Inputs(installed: installed), "MeshForgeCloud").Ids.Order());

        installed.Remove("MeshForge");
        Assert.Contains("MeshForge", Run(Fixtures.Inputs(installed: installed), "MeshForgeCloud").Ids);

        // Pinned, it stays, and Cloud is simply current: nothing was held back.
        installed["MeshForge"] = "0.3.1";
        var pinned = Run(Fixtures.Inputs(installed: installed, pins: new Dictionary<string, string> { ["MeshForge"] = "0.3.1" }), "MeshForgeCloud");
        Assert.Equal(["MeshForgeCloud"], pinned.Ids);
        Assert.Empty(pinned.Held);
    }

    [Fact]
    public void A_missing_dependency_is_installed()
    {
        var run = Run(Fixtures.Inputs(installed: Behind("MeshForgeCloud")), "MeshForgeCloud");
        Assert.Equal(["MeshForge", "MeshForgeCloud"], run.Ids);
        Assert.Equal("Also installs MeshForge.", run.AlsoLine);
    }

    [Fact]
    public void A_pinned_dependency_holds_back_what_needs_it_and_says_why()
    {
        var inputs = Fixtures.Inputs(installed: Behind("MeshForge", "MeshForgeCloud", "MotionForge"), pins: new Dictionary<string, string> { ["MeshForge"] = "0.3.1" });
        var run = Run(inputs, "MeshForgeCloud", "MotionForge");
        Assert.Equal(["MotionForge"], run.Ids);
        var held = Assert.Single(run.Held);
        Assert.Equal((HoldReason.Pinned, "MeshForge"), (held.Reason, held.Dependency));
        Assert.Equal("MeshForgeCloud was not updated: it needs MeshForge, which is pinned at 0.3.1. Unpin MeshForge first.", held.Message);
        Assert.StartsWith("Cannot be updated yet: it needs MeshForge", Run(inputs, "MeshForgeCloud").Preview);
        // Asked for by name, a pinned one is updated, as before.
        Assert.Equal(["MeshForge", "MeshForgeCloud"], Run(inputs, "MeshForge").Ids);
    }

    [Fact]
    public void A_pinned_plugin_is_not_taken_along_and_is_named()
    {
        var inputs = Fixtures.Inputs(installed: Behind("MeshForge", "MeshForgeCloud"), pins: new Dictionary<string, string> { ["MeshForgeCloud"] = "0.3.0" });
        var run = Run(inputs, "MeshForge");
        Assert.Equal(["MeshForge"], run.Ids);
        Assert.StartsWith("MeshForgeCloud is pinned, so it stays at 0.3.0.", Assert.Single(run.Stays));
    }

    [Fact]
    public void A_dependency_that_is_not_on_the_account_holds_back_what_needs_it()
    {
        var installed = Behind("MeshForge");
        installed["MeshForgeGarmentToolset"] = "0.1.0";
        var run = Run(Fixtures.Inputs(installed: installed), "MeshForgeGarmentToolset");
        Assert.Empty(run.Ids); // and MeshForge is not updated for something that stays
        Assert.Equal("MeshForgeGarmentToolset was not updated: it needs MeshForgeGarment, which is not on your account.", Assert.Single(run.LeftLines));

        var owned = Run(Fixtures.Inputs(installed: installed, owned: ["MeshForgeGarment"]), "MeshForgeGarmentToolset");
        Assert.Equal(["MeshForge", "MeshForgeGarment", "MeshForgeGarmentToolset"], owned.Ids);
    }

    [Theory]
    [InlineData("0.2.0", true)]  // the newest build is a Lite one: it comes along as Lite
    [InlineData("0.3.0", false)] // Lite starts later: only a licence brings the build the toolset may need
    public void Lite_rules_hold_for_a_dependency(string tierSince, bool comes)
    {
        var m = Fixtures.Manifest();
        VersionInfo V(string v, string at) => new() { Version = v, Engine = "5.8", Channel = "stable", ReleasedAt = at };
        m.Plugin("TerrainForge")!.Versions = [V("0.1.0", "2026-10-29"), V("0.2.0", "2026-11-20")];
        m.Plugin("TerrainForgeToolset")!.Versions = [V("0.1.0", "2026-10-29"), V("0.2.0", "2026-11-20")];
        var inputs = Fixtures.Inputs(installed: new Dictionary<string, string> { ["TerrainForge"] = "0.1.0", ["TerrainForgeToolset"] = "0.1.0" }) with
        {
            Manifest = m, Licensed = new HashSet<string>(),
            Offers = AccountCatalogue.Parse($$"""{ "plugins": [ { "id": "TerrainForge", "tier": "lite", "tierSince": "{{tierSince}}", "versions": [] } ] }"""),
        };
        var run = Run(inputs, "TerrainForgeToolset");
        if (comes) { Assert.Equal(["TerrainForge", "TerrainForgeToolset"], run.Ids); return; }
        Assert.Empty(run.Ids);
        Assert.Equal("TerrainForgeToolset was not updated: it needs TerrainForge 0.2.0, which this account needs a licence for.", Assert.Single(run.LeftLines));
        Assert.Equal(["TerrainForge", "TerrainForgeToolset"], Run(inputs with { Licensed = new HashSet<string> { "TerrainForge" } }, "TerrainForgeToolset").Ids);
    }

    [Fact]
    public void A_project_never_gets_a_plugin_over_an_older_dependency_in_its_engine()
    {
        PlanInputs Project(string engineCopy) => Fixtures.Inputs(installed: Behind("MeshForgeCloud")) with
        {
            TargetKind = "project", ProvidedElsewhere = new Dictionary<string, string> { ["MeshForge"] = engineCopy },
        };
        var old = Run(Project("0.3.1"), "MeshForgeCloud");
        Assert.Empty(old.Ids);
        Assert.Equal(HoldReason.Elsewhere, Assert.Single(old.Held).Reason);
        Assert.Contains("Update that one to 0.3.2 first.", old.Preview);
        Assert.Equal(["MeshForgeCloud"], Run(Project("0.3.2"), "MeshForgeCloud").Ids);
        Assert.Equal(["MeshForgeCloud"], Run(Project(""), "MeshForgeCloud").Ids); // a source tree without a version: its owner knows
    }

    [Fact]
    public void A_dependency_without_a_build_for_the_engine_holds_back_what_needs_it()
    {
        var inputs = Fixtures.Inputs(installed: new Dictionary<string, string>());
        inputs.Manifest.Plugin("MeshForge")!.Versions.Clear();
        var run = Run(inputs, "MeshForgeCloud");
        Assert.Empty(run.Ids);
        Assert.Equal("MeshForgeCloud was not installed: it needs MeshForge, which has no build for Unreal Engine 5.8 yet.", Assert.Single(run.LeftLines));
    }

    [Fact]
    public void Update_all_takes_a_labs_tool_along_only_when_what_it_needs_changes()
    {
        var list = UpdatePlanner.Build(Fixtures.Inputs(installed: Behind("MeshForge", "MeshForgeTrellis")));
        Assert.DoesNotContain("MeshForgeTrellis", list.UpdateAllIds);
        Assert.Equal(["MeshForge", "MeshForgeTrellis"], list.Run.Ids);
        Assert.StartsWith("Updates 1 tool. Also updates ", list.UpdateAllTip);
        Assert.DoesNotContain("left as", list.UpdateAllTip);
    }

    [Fact]
    public void The_update_all_tip_does_not_count_a_tool_that_has_to_wait()
    {
        var pins = new Dictionary<string, string> { ["MeshForge"] = "0.3.1" };
        string Tip(params string[] ids)
        {
            var installed = Behind(ids);
            installed["MeshForgeGarment"] = "0.2.0"; // a tool of its own that needs MeshForge
            return UpdatePlanner.Build(Fixtures.Inputs(installed: installed, owned: ["MeshForgeGarment"], pins: pins)).UpdateAllTip;
        }
        Assert.StartsWith("Nothing can be updated yet. ", Tip("MeshForge"));
        Assert.Contains("which is pinned at 0.3.1. Unpin MeshForge first.", Tip("MeshForge"));
        Assert.StartsWith("Updates 1 tool. ", Tip("MeshForge", "MotionForge"));
    }

    [Fact]
    public void A_project_with_its_own_older_copy_is_named_after_its_engine_changed()
    {
        var game = Path.Combine("D:", "Work", "Game", "Plugins", "AutomationForge");
        InstalledPlugin At(string id, string version, string kind, string root, string engine = "5.8") =>
            new() { Plugin = id, Version = version, Engine = engine, TargetKind = kind, TargetRoot = root };
        IReadOnlyList<string> Lines(params InstalledPlugin[] receipts) =>
            UpdateRun.ProjectsLeftBehind(Fixtures.Manifest(), receipts, "5.8", Settings.Stable, ["MeshForge"]);

        Assert.Equal("Game has its own MeshForgeCloud, made for the older version. Update it there before you open Game.",
            Assert.Single(Lines(At("MeshForgeCloud", "0.3.0", "project", game), At("MotionForge", "0.4.0", "project", game))));
        Assert.Empty(Lines(At("MeshForgeCloud", "0.4.0", "project", game)));                                             // the newest already
        Assert.Empty(Lines(At("MeshForgeCloud", "0.3.0", "project", game), At("MeshForge", "0.3.1", "project", game)));  // and its own MeshForge with it
        Assert.Empty(Lines(At("MeshForgeCloud", "0.3.0", "engine", game)));
        Assert.Empty(Lines(At("MeshForgeCloud", "0.3.0", "project", game, engine: "5.7")));
    }

    // ── the track planner ────────────────────────────────────────────────

    [Fact]
    public void A_track_updates_the_installed_tools_that_need_what_it_updates()
    {
        // The Characters track with MeshForge ticked and no engine; TRELLIS and Cloud are here from before.
        var inputs = Fixtures.Inputs(installed: Behind("MeshForge", "MeshForgeCloud"));
        var track = inputs.Catalogue.Tracks.First(t => t.Capabilities.Any(c => c.Product == "meshforge"));
        var cap = track.Capabilities.First(c => c.Product == "meshforge");
        var none = new Dictionary<string, IReadOnlyCollection<string>> { [cap.Id] = [] };
        var plan = TrackPlanner.Plan(track, new TrackSelection([cap.Id], none), inputs);
        var cloud = Assert.Single(plan.Items, i => i.Id == "MeshForgeCloud");
        Assert.Equal((PlanRole.Dependant, PlanAction.Update, "0.3.0"), (cloud.Role, cloud.Action, cloud.InstalledVersion));
        Assert.True(plan.Ids.ToList().IndexOf("MeshForge") < plan.Ids.ToList().IndexOf("MeshForgeCloud"));

        // Cloud pinned: the track leaves it and says so.
        var pinned = TrackPlanner.Plan(track, new TrackSelection([cap.Id], none), inputs with { Pins = new Dictionary<string, string> { ["MeshForgeCloud"] = "0.3.0" } });
        Assert.DoesNotContain("MeshForgeCloud", pinned.Ids);
        Assert.Contains(pinned.Drops, d => d.Reason == PlanDrop.Held && d.Message.Contains("is pinned"));
    }

    [Fact]
    public void A_track_does_not_install_an_engine_over_a_pinned_tool()
    {
        var inputs = Fixtures.Inputs(installed: Behind("MeshForge"), pins: new Dictionary<string, string> { ["MeshForge"] = "0.3.1" });
        var track = inputs.Catalogue.Tracks.First(t => t.Capabilities.Any(c => c.Product == "meshforge"));
        var cap = track.Capabilities.First(c => c.Product == "meshforge");
        var cloud = inputs.Catalogue.ProductOfComponent("MeshForgeCloud")!.Slug;
        var plan = TrackPlanner.Plan(track, new TrackSelection([cap.Id], new Dictionary<string, IReadOnlyCollection<string>> { [cap.Id] = [cloud] }), inputs);
        Assert.DoesNotContain(plan.Items, i => i.Id == "MeshForgeCloud");
        Assert.Equal("0.3.1", Assert.Single(plan.Items, i => i.Id == "MeshForge").Version); // what is here, not what is out
        Assert.Contains(plan.Drops, d => d.Id == "MeshForgeCloud" && d.Reason == PlanDrop.Held && d.Message.Contains("pinned at 0.3.1"));
    }

    // ── while it installs ────────────────────────────────────────────────

    [Fact]
    public void A_failure_holds_back_what_needs_it_and_nothing_else()
    {
        var guard = new RunGuard(Fixtures.Manifest());
        guard.Failed("MeshForge", wasInstalled: true);
        Assert.Equal("MeshForge", guard.HeldBy("MeshForgeCloud"));
        Assert.Equal("MeshForge", guard.HeldBy("MeshForgeTrellisToolset")); // through TRELLIS
        Assert.Null(guard.HeldBy("MotionForge"));
        Assert.Null(guard.HeldBy("MeshForge"));
        Assert.Null(guard.Warning()); // nothing changed, so everything here still fits together
    }

    [Fact]
    public void A_plugin_left_behind_by_a_dependency_that_changed_is_named()
    {
        var guard = new RunGuard(Fixtures.Manifest());
        guard.Changed("MeshForge");
        guard.Failed("MeshForgeCloud", wasInstalled: true);
        guard.Failed("MeshForgeToolset", wasInstalled: false); // never here: nothing to load
        Assert.Equal("MeshForgeCloud is still the older version, and what it needs was updated. Update again before you open Unreal.", guard.Warning());
    }

    [Fact]
    public void Stopping_halfway_names_what_was_left_behind()
    {
        var guard = new RunGuard(Fixtures.Manifest());
        guard.Changed("MeshForge");
        guard.Stopped([("MeshForgeCloud", true), ("MeshForgeTrellis", false), ("MotionForge", true)]);
        Assert.StartsWith("MeshForgeCloud is still the older version", guard.Warning());
    }

    [Fact]
    public void Components_are_named_as_a_person_knows_them()
    {
        var cat = Fixtures.Catalogue();
        Assert.Equal("MeshForge", cat.ComponentName("MeshForge"));
        Assert.Equal("Agent access for MeshForge", cat.ComponentName("MeshForgeToolset"));
        Assert.Equal("BrandNewTool", cat.ComponentName("BrandNewTool"));
        Assert.EndsWith(" engine", cat.ComponentName("MeshForgeTrellis"));
    }
}
