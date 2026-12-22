<p align="center"><a href="https://kovati.dev/download/"><img src="https://raw.githubusercontent.com/AutomationForgeHQ/.github/main/profile/assets/hub.jpg" width="100%" alt="Kovati Hub: one free app that installs and updates every tool you own" /></a></p>

<p align="center">Part of <a href="https://kovati.dev"><b>Kovati</b></a>, production tools for Unreal games<br />
<a href="https://kovati.dev/download/"><b>Download the Hub</b></a> · <a href="https://kovati.dev">Site</a> · <a href="https://docs.kovati.dev">Documentation</a> · <a href="https://kovati.dev/discord">Discord</a></p>

# Kovati Hub and the forge CLI

[Kovati](https://kovati.dev) makes production tools for Unreal games: characters, animation, worlds and stories, made inside the editor. Every step works by hand, and AI and agents are there when you want them.

This repository is how those tools reach your machine: the **hub**, a free app that installs and updates every tool you own, the `forge` command line that does the same from a terminal, and the release **manifest** both read. Each open plugin has its own repository under this organisation; builds for every free plugin are published on [`releases`](https://github.com/AutomationForgeHQ/releases).

The repository keeps its name, `automation-forge`, because installed hubs, CI and the account service find releases here.

Built by [Kovati](https://kovati.dev), owned by MetaWorx LLC. © Bojan Andrejek / MetaWorx LLC.

## Documentation

This README is the technical reference: the manifest's shape, the hub and CLI, machine configuration, releases. What each tool does, with films of it working, is on [kovati.dev](https://kovati.dev) and in the wiki at [docs.kovati.dev](https://docs.kovati.dev). The short pages in **[docs/](docs/README.md)** cover the rest:

- [docs/GETTING-STARTED.md](docs/GETTING-STARTED.md): install the hub, sign in, get a tool running.
- [docs/PLUGINS.md](docs/PLUGINS.md): every tool's goal, current features and honest status.
- [docs/DISTRIBUTION.md](docs/DISTRIBUTION.md): open, Fab and paid, explained, with the full per-plugin table.
- [docs/ACCOUNTS.md](docs/ACCOUNTS.md): the account system in depth.
- [docs/PLAYABLE-OPS.md](docs/PLAYABLE-OPS.md) and [docs/MANIFESTO.md](docs/MANIFESTO.md): the thinking behind the tools, for those who want it.

Elsewhere: the [site](https://kovati.dev), the [account app](https://app.kovati.dev), the [whitepaper](https://kovati.dev/whitepaper), and the [org profile](https://github.com/AutomationForgeHQ).

## The manifest

[`manifest.json`](manifest.json) is the one document the hub, the `forge` CLI and the website read to know what exists and where to get it. It is generated, never edited by hand — every plugin release regenerates it from CI, and by hand it is:

```
python tools/build_manifest.py --forge <path to the forge monorepo>
```

The generator joins five sources of truth:

- the GitHub Releases on `releases`: what is downloadable, for `open` and `fab` plugins;
- the paid catalogue that the account app serves at `app.kovati.dev/api/paid-releases`: a `paid` plugin's versions, sizes and checksums, never where to download them;
- the plugin register in the monorepo: what each plugin is (set, role, distribution);
- each plugin's descriptor: its dependencies;
- each plugin's `CHANGELOG.md`: what every version changed.

It takes every public checksum from GitHub's own per-asset digest, so nothing is downloaded to build it.

Shape, abridged:

```jsonc
{
  "schemaVersion": 1,
  "generatedAt": "2026-08-28T12:00:00Z",
  "channels": ["stable", "nightly"],
  "sets":    [ { "id": "montageforge", "name": "MontageForge", "members": ["MontageForge", "MontageForgeToolset"] } ],
  "plugins": [ {
    "id": "MontageForge",
    "set": "montageforge",
    "role": "core",                       // core · provider · addon · adapter · toolset
    "distribution": "open",               // open · fab · paid
    "dependencies": [],                   // other plugins in this manifest, by id
    "source": "https://github.com/AutomationForgeHQ/MontageForge",   // null until the mirror exists
    "versions": [ {
      "version": "0.1.0", "engine": "5.8", "platform": "Win64", "channel": "stable",
      "url": "https://github.com/AutomationForgeHQ/releases/releases/download/montageforge-v0.1.0/MontageForge-0.1.0-UE5.8-Win64.zip",
      "size": 9099943,
      "sha256": "b7825e37…",
      "symbols": "…-symbols.zip",
      "releasedAt": "2026-08-28T10:00:04Z",
      "notes": "https://github.com/AutomationForgeHQ/releases/releases/tag/montageforge-v0.1.0"
    } ],
    "changelog": [ {                      // every versioned section of CHANGELOG.md, newest first
      "version": "0.1.0", "date": "2026-08-28",
      "body": "### Added\n- …"            // the Markdown under the heading
    } ]
  } ]
}
```

Versions are newest first per engine. `changelog` is what the hub's **What's new** shows: every section
newer than the installed version, up to the one offered. It is read from the monorepo rather than from
the releases, so a `paid` plugin has its notes here too. A paid plugin's versions carry `url`, `symbols`
and `notes` as `null`, because the account app hands out the build after an entitlement check. A `fab` or `paid` plugin's package carries binaries and public headers only; an `open` plugin's carries its source. The manifest is served from this repository's raw URL.

## The hub and the CLI

**Download:** [`AutomationForge-Setup.exe`](https://github.com/AutomationForgeHQ/automation-forge/releases/latest/download/AutomationForge-Setup.exe)
— Windows 10/11 x64, per-user, no administrator prompt. It installs the hub and
`forge`, adds `forge` to PATH, and can start the hub with Windows. Portable:
[`AutomationForge-Hub-win-x64.zip`](https://github.com/AutomationForgeHQ/automation-forge/releases/latest/download/AutomationForge-Hub-win-x64.zip),
[`forge-win-x64.zip`](https://github.com/AutomationForgeHQ/automation-forge/releases/latest/download/forge-win-x64.zip),
[`SHA256SUMS.txt`](https://github.com/AutomationForgeHQ/automation-forge/releases/latest/download/SHA256SUMS.txt).
Asset names never carry a version, so those links always point at the newest
stable release.

This stable hub still calls itself *Automation Forge* in its window and in
Windows. The next one, *Kovati Hub*, is in beta: it installs beside this one from
[kovati.dev/download](https://kovati.dev/download/#beta), and both use the same
sign-in, licence and installed plugins.

Both share `src/Forge.Core` — manifest, release discovery, engines, installs,
receipts, project descriptors, settings.

```
forge engines                       the Unreal installations on this machine
forge list [--engine 5.8]           every set and plugin, with what is installed
forge install montageforge          a set, or a plugin, dependencies first, into the newest engine with builds
forge install montageforge --engine 5.8   into that engine
forge install MotionForge --project C:\Games\MyGame   into a project instead
forge update                        everything on a target to its latest
forge uninstall MontageForge
forge migrate                       move an older hub's engine installs into Marketplace
forge enable MontageForge --project C:\Games\MyGame   the .uproject edit
forge channel [stable|nightly]      the channel both surfaces follow
forge claim <set|plugin>            add free plugins to your account, without installing
forge login · logout · whoami       one account for the site, the hub and the CLI
forge licence [--json]              the licence paid plugins read: what it covers, until when
forge licence refresh [--json]      fetch it now (exit 0 current, 4 not signed in, 5 not now, 7 did not verify, 8 off)
forge licence path                  where licence.json is
```

Nothing installs without an account. A free plugin is added to it as it
installs; a paid one is bought on the account site. TerrainForge and SkinForge
also have a free Lite tier, which installs without buying and becomes Full when
you do, with no reinstall. Signing in opens the account site in the browser; when you say yes there, the
session is handed to this machine over the loopback and kept under DPAPI — no
password passes through the desktop.
Creating an account, signing the hub in, and how it all works:
[docs/ACCOUNTS.md](docs/ACCOUNTS.md). In an engine, plugins go to
`Engine/Plugins/Marketplace/AutomationForge`, beside what Fab installs: on a launcher
engine that is the only folder whose build rules UnrealBuildTool compiles on demand,
and a plugin anywhere else in `Engine/Plugins` stops every C++ build on that engine.
Hubs before 0.4.3 used `Engine/Plugins/AutomationForge`; install, update, uninstall
and `forge migrate` move those installs over, and the hub offers it in its footer.
A target under Program Files makes the CLI relaunch itself elevated once. The hub (`src/Forge.Hub`, Avalonia) is the same
core with a window, and it is resident: an icon by the clock, a check every four
hours over every engine and project it installed into, a Windows notification
when something new appears, and it replaces itself through the installer when a
newer hub is released. Settings
(`%LOCALAPPDATA%\AutomationForge\settings.json`): channel, start with Windows,
keep running in the tray, notifications, and one extra folder of plugins to look
at.

## What the hub does for a machine

Two tabs and three drawers, added in 0.3.0.

**Plugins** is the catalogue: sets, one action per plugin, engine picker, update
counts. A paid plugin with a free tier has two until you buy it, **Install Lite**
and **Buy Full**. A paid plugin you bought, or one with a free tier, says where
its licence stands. The picker opens on the newest engine the plugins have builds
for; on any other engine a row says which one it is available for. The hub
relaunches itself headless and elevated for engine installs. **What's
new**, beside a plugin's Update button, lists every release since the version you
have, skipped ones included, with each one's notes, paid plugins too. The notes
travel in the manifest, read from each plugin's `CHANGELOG.md`, so the window works
offline from the cached catalogue.

**Runners** is what this machine can run. Today those are the Docker containers
of MotionForge Kimodo, FaceForge ACE and SurfaceForge Local, and for the first
two a GPU rented by the hour. Docker state and
container state are read from Docker itself, and Start and Stop act on it — the
point being that starting a runner is something you do *before* opening an
editor, or after one has failed to start.

**Keys**, **Settings** and the account are drawers over one scrim; opening any
closes the others. Keys reach the Windows Credential Manager directly, at exactly
the entries the plugins use, so a key set in either place is set for both.

### How it knows any of that: `Config/ForgeMachine.json`

**The hub cannot ask a plugin anything.** It is a separate process that may run
with no editor open at all. So a plugin *declares* what it needs from the machine
in `Config/ForgeMachine.json`, and the hub reads it — nothing here is hard-coded,
and a plugin written next year needs no change to this application.

It only works if the file is actually in the package, which is less obvious than
it sounds: the engine's own `BuildPlugin` filter does not include `Config/`, so
every release published before 2026-09-08 left it behind and the Keys and Runners
pages were empty for anything installed from one. Plugins now carry a
`Config/FilterPlugin.ini` naming it, and CI fails a build that drops it.

```jsonc
{
  "keys": [ {
    "id": "MotionForge.Uthana",
    "displayName": "Uthana",
    "owner": "MotionForge",
    "purpose": "Motion generation through Uthana. Without it this provider cannot be used.",
    "optional": false,
    "helpUrl": "https://www.uthana.com",
    "vaultEntry": "MotionForge/Uthana",              // the Credential Manager target
    "environmentVariable": "MOTIONFORGE_UTHANA_KEY"  // consulted when the vault has nothing
  } ],
  "runners": [ {
    "id": "Kimodo",
    "displayName": "Kimodo",
    "compose": "Runner/docker-compose.yml",   // the editor uses it; the hub only reports it
    "composeProject": "runner",               // how the hub finds the container, by label
    "service": "runner",
    "image": "motionforge/kimodo-runner:1.0",
    "signatureLabel": "com.blackcode.motionforge.runner",
    "health": "http://127.0.0.1:8757/health",
    "cloud": { "provider": "runpod", "keyId": "Kimodo.Runpod", "podName": "motionforge-kimodo" }
  } ]
}
```

The keys block is exactly the static half of the editor's own `FForgeKeyProvider`.
The other half is closures over the plugin's credential store, which cannot cross
a process boundary — so the hub reads the metadata from the file and performs the
operations itself, against the same vault entry.

**The blob is UTF-8 and not null-terminated.** The plugins write it with
`FTCHARToUTF8` and read it with `FUTF8ToTCHAR`, sized by the exact byte count;
anything else touching that row must match, or it writes an entry the editor
decodes as mojibake.

### Where it looks, and what it deliberately does not do

Three roots: **every engine's** `Plugins/Marketplace/AutomationForge` (and the
older `Plugins/AutomationForge` until it is moved), **everywhere the hub
has installed** (from its own receipts, which covers project installs), and **one
folder named in Settings** — for whoever is writing a plugin, whose working tree
is not a release and never will be one.

Three things stay in the editor, and the reason is the same each time: they need
knowledge the hub does not have.

- **Creating a container.** The compose file interpolates a model cache, a token
  and a signature that only the plugin knows. The hub finds containers by the
  labels compose stamps on them, and starts and stops them by id, which needs
  none of that.
- **Renting a GPU.** Which card, in which region, under what price ceiling is a
  decision made against what a model needs. The hub lists what is rented, says
  what it costs, and stops or releases it.
- **Testing a key.** One authenticated call in the provider's own shape. Offering
  it here would mean a second copy of every provider's authentication.

### Versions, channels, releases

- `VERSION` at the root is the version being worked on; `Directory.Build.props`
  stamps it into every assembly. **Bump it right after a release.**
- A stable release is the tag `v<VERSION>` — `release.yml` refuses a tag that
  does not match the file, builds with `build.yml`, and publishes.
- `nightly.yml` builds `main` every night it moved, as
  `<VERSION>-nightly.<yyyymmdd>`, a GitHub pre-release; nightlies older than
  fourteen days are pruned. The hub's **nightly** channel sees pre-releases
  (of the hub and of the plugins — a plugin pre-release on `releases` is a
  nightly there too); **stable** never does. On nightly, whichever is newest
  wins, so a stable release published after a nightly takes over.
- `tools/publish.ps1 [-Version x.y.z]` is the whole build locally — the same
  script CI runs. It needs Inno Setup 6 (`winget install JRSoftware.InnoSetup`)
  or `-SkipInstaller`.
- The installer is unsigned until the code-signing certificate arrives;
  Windows will ask to confirm the first run.
