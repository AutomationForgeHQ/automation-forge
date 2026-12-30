# Kovati Hub v2: build notes

Working notes for Kovati Hub v2, built from `KOVATI_HUB_V2_UX_SPEC.md` (19 November 2026). Betas 0.5.0-beta.1 to
beta.9 are public, as GitHub pre-releases (`kovati-hub-v*`); 0.5.0-beta.10 is prepared here and not released yet.

## Slice 0: three technical tests (19 November 2026, 02:30)

Run with the headless renderer in `tests/Forge.Hub.Snapshots` (Avalonia 12.1.1 headless platform, drawn by Skia,
no desktop window):

    dotnet run --project tests/Forge.Hub.Snapshots -- <out dir> slice0 <loop.webp> <still.jpg>

| # | Question | Answer | Evidence |
|---|---|---|---|
| 1 | Does `FontStretch="SemiExpanded"` widen the embedded variable Archivo? | **No.** Neither does `FontWeight`: Avalonia draws an embedded variable font at its default instance only (wght 600, wdth 100). Every Archivo text in 0.4.4 was SemiBold. "What do you want to make?" at 40 px measured 502 px at Normal, SemiExpanded and Regular alike. | `hub_slice0_1_fontstretch.png` |
| 1 | Fallback taken | The written fallback, extended: four static cuts made with fontTools (`tools/make_archivo_cuts.py`): `Archivo` Regular 400, Medium 500, SemiBold 600, and `Archivo Display` SemiBold 600 at width 115 for the `display-*` styles. After the swap Regular measures 486 px, SemiBold 502 px, the display cut 592 px. The variable file is removed from the assets. | `hub_slice0_1b_static_cuts.png` |
| 2 | 264 × 330 card, radius 16, `ClipToBounds`, picture at 1.04, amber glow: clean corners at 100 % and 150 %? | **Yes**, with one rule: the ring is its own `Border` drawn over the clipped picture (a ring on the clipping `Border` is painted under a picture that overflows it), and the glow sits on an outer `Border` that does not clip. Both a `ScaleTransform` and a negative margin give clean corners. 150 % was rendered as the whole tree under a 1.5 scale, which is what a 150 % window applies at its root; an off-screen `RenderTargetBitmap` at 144 dpi draws clips and transforms at mixed scales in headless, and is not a test of a window. | `hub_slice0_2_card_100.png`, `hub_slice0_2_card_150.png`, `hub_slice0_2_card_150_rendertransform.png` |
| 3 | `SKCodec` on an animated WebP from `v2/public/media/motionforge/card.mp4` (12.2's ffmpeg line) | **Yes.** SkiaSharp 3.119.4 opens it as WebP: 480 × 600, 67 frames, 83/84 ms each (5.58 s), 447 KB. Frame 33 decoded with its required frame and drawn into an Avalonia `Bitmap`. The film-strip fallback is not needed. | `hub_slice0_3_webp_frame.png` |

The images are in `C:\UNREAL\Colony_NP24\.playwright-mcp\` (outside this repository).

## What is built (slices 1 to 4)

Slice 5 is built for the catalogue and the stills (below); its loops (`LoopImage`) and the film overlay (web view)
are not: the site has no WebP loops yet, so cards keep their stills and "The film" still opens kovati.dev. Slice 6
(the cart, the offline strip, `kovatihub:`) is not started: it waits on the account app's cart.

## Slice 5: the catalogue and its pictures from the website (19 November 2026, evening)

- The website writes the catalogue: `npm run hub-catalogue` in `AutomationForge-website/v2` builds
  `v2/public/hub/catalogue.json` from the site's own data (`lib/catalogue.ts`, the track files, `lib/tools/*`,
  `lib/featured.ts`) plus `lib/hub.ts` (only what the site has no field for: capabilities, agent components, needs,
  runners, `always`). It refuses a component the manifest lacks, a product claimed twice, a dangling capability.
  It deploys with the site at `https://kovati.dev/hub/catalogue.json`.
- The Hub fetches it when the window opens and with every update check (`CatalogueClient`, ETag, 30 s timeout),
  keeps it in the data folder, and uses the newest `generatedAt` of that copy and the installer's. A newer copy
  reopens the pages in place. Offline or failing, nothing changes and nothing is said.
- Stills: dev folder, disk cache (`<data>\media`, keyed by the whole path with its `?v=`), installer's set, then
  a download from the site's own host (`MediaCache`: images only, 12 MB a file, three at a time, 200 MB in all).
- The Kovati foundation: `always` holds AutomationForgeHub (the menu and the keys) and AutomationForge (the
  ledger), with the ledger's agent tools behind the agents switch. Every engine install carries them first;
  Library and Components show them as KOVATI FOUNDATION.
- `python tools/sync_hub_catalogue.py` (no arguments) copies the generated file and its stills into
  `src/Forge.Hub/catalogue`: the first-run and offline copy only.

### Adding a product or a kit, without a Hub release

1. Website: add it to `v2/lib/catalogue.ts` (and its page in `v2/lib/tools/` if it has one); in `v2/lib/hub.ts` add
   only what the site lacks (agent components, needs, a capability on a track). Its pictures go under `v2/public/media`.
2. Its plugin must be in the release manifest (released the usual way); the Hub installs through the manifest.
3. `npm run hub-catalogue` in `v2/`, commit the files it names, deploy the site. Hubs pick it up at their next start
   or update check (every 15 minutes, with ETags: an unchanged catalogue is a 304).

### Switches for local work

    $env:FORGE_SITE_URL = 'http://localhost:3002'      # catalogue and pictures from the v2 dev server
    $env:FORGE_CATALOGUE_URL = 'off'                   # or another address for the catalogue alone
    $env:FORGE_HUB_OPEN = 'product:roads-kit'          # browse | library | components | track:<slug> | product:<slug>

## 0.5.0-beta.3: Unreal Engine versions and projects (20 November 2026)

Built from `HUB_ENGINES_PROJECTS_DESIGN.md` (slices 1, 2, 3 and 5 of it; the CI matrix of slice 4 is not here).

- **Targets.** The footer, a track's "Install into" and a product page choose from one list: every Unreal Engine
  ("Unreal Engine 5.8.4 (all projects)"; "· no Kovati builds yet" when the manifest has none for it) and every
  project whose engine is on this computer ("Colony_NP24 · project on Unreal Engine 5.8.4"). Choosing a project
  selects its engine too. `HubState.LastTarget` is the target's plugin root, an engine's or a project's.
- **Availability per version.** `TrackPlanner.AvailabilityOf`: built, not built for this version, or not released.
  Rows, cards and product pages say "Not built for Unreal Engine 5.7 yet." and are not installable; a track on
  an engine without any build says "No builds for Unreal Engine 5.7 yet" and which versions have them.
- **Projects page** (a place in the bar, between Library and Browse: Library is about the one chosen target, this
  page is about every project, and a project is itself a target). Per project: engine (from EngineAssociation:
  a version, a source build's GUID through `HKCU\...\Unreal Engine\Builds`, or the engine folder it sits in; "not
  installed" otherwise), C++ or Blueprint, source control, read-only, open in Unreal; per Kovati tool: in the
  project (Kovati Hub's own folder or a copy of the project's own), from the engine, or both (the project copy
  overrides), on or off and why, version, update. Actions: turn on/off (one .uproject entry), update or remove Kovati
  Hub's own copy, "Install tools here" (the project becomes the target), open folder, open in Unreal.
- **Discovery** (`ProjectLocator`, the same for `forge projects`), never a disk search: every
  `%LOCALAPPDATA%\UnrealEngine\<version>\Saved\Config\WindowsEditor\EditorSettings.ini` (`RecentlyOpenedProjectFiles`,
  `CreatedProjectPaths` one level deep), the launcher's `%LOCALAPPDATA%\EpicGamesLauncher\Saved\Config\WindowsEditor\GameUserSettings.ini`
  `[Launcher] CreatedProjectPaths`, `Documents\Unreal Projects`, the folders in Settings → Project folders (two
  levels, 4,000 folders, 4 seconds each, then it says where it stopped), the receipts and the projects chosen
  before. Merged by path; gone, `Saved\`, `Intermediate\` and `HostProject` projects drop out. Off the UI thread, at
  start (after the list of tools) and on Check now; the last result is kept in `hub-state.json` (`projectCache`,
  `projectFolders`; unknown fields are now kept when the file is written).
- **Safety.** Nothing is written to a project whose editor has it open (`EditorProcesses`: the .uproject on an
  UnrealEditor command line). An editor whose command line cannot be read asks first. A read-only .uproject is
  refused, never made writable. C++ projects: "rebuild it in your IDE"; Binaries and Intermediate are never
  touched. Source control: a line about the changed .uproject or the new Plugins/AutomationForge; no VCS command.
- **Foundation policy for projects.** A project install carries the Kovati foundation (`always`) into the project,
  each piece its engine does not already have (`PlanInputs.FoundationInProject`); what the project has from its
  engine or a copy of its own is never installed a second time (Unreal refuses two plugins of one name) and never
  offered as a project update.
- **.uproject edits** keep the file as it was: one token, or one entry in the shape of the others (tabs/CRLF,
  spaces/LF, one-line files), BOM or none, key order, trailing newline; a temp file and a move.
- **CLI.** `forge projects [--json]`; `forge engines` shows builds per version; `--project` resolves a GUID
  association through the registry (before, a GUID was taken for a version and found no build); writes into a
  project refuse while its editor is open (`--yes` when it cannot be told).

Switches: `FORGE_HUB_OPEN=projects`, `FORGE_HUB_TARGET=<project name or .uproject>`, `FORGE_UNREAL_RECORDS=off|<folder>`
(no Unreal records, or a folder read in place of `%LOCALAPPDATA%`). Screens from fixed data:

    dotnet build tests/Forge.Hub.Snapshots -o D:\UNREAL\ColonyDownloads\hub-b3-snapshots-bin
    $env:FORGE_REPO = 'C:\UNREAL\AutomationForge'
    D:\UNREAL\ColonyDownloads\hub-b3-snapshots-bin\Forge.Hub.Snapshots.exe <out dir> beta3

**Before another Unreal version can be offered** the manifest must carry builds with `engine: "5.7"` (or 5.9):
the forge monorepo's `build-plugin.yml` builds 5.8 only (one `UE_ROOT`, one runner label). It needs a matrix per
version, runners with that Unreal installed, an add-an-asset dispatch for a version built later, and
`build_manifest.py`/`refresh_paid_manifest.py` already read the version from the asset name. Declared statuses
("planned", "preview") and `compatibleChangelist` are not in the manifest yet, so the Hub can only say "not built".

## The signed licence (licensing plan step 2, 20 November 2026; in the betas since 0.5.0-beta.4, in Hub 0.4.5)

Built from `LICENSING_STRATEGY.md` (step 2) and `KOVATI_HUB_PLAN.md` 5.3, against the account API's `GET /licence`.
Code: `src/Forge.Core/Licence/`; the window in `MainViewModel.Licence.cs`; the CLI `forge licence`.

- **When.** At sign-in (always), at start and from the 15-minute watcher (only once the last good fetch is 20 hours old),
  and always on Check now (Settings' too, from beta.8), the tray's Check for updates now (from beta.8), Restore licence,
  a purchase seen on the account (from beta.8), and `forge licence refresh`. A 429's `Retry-After` holds for every call
  (the server allows 20 an hour per account). After a 429, 5xx or licence-off the automatic check waits an hour.
- **Outcomes.** 200: verified, for this account, newer: stored. 401/403: the file is removed. 503 `licence-off` or a
  404 (route not there): "licences are off", nothing alarming. 429, 5xx, offline, a timeout: the file stays, nothing
  is said. A licence that does not verify or is for another account is never stored.
- **Keys.** `LicenceKeys.BuiltIn` (kid to base64url raw 32-byte Ed25519 key); `k1` is the live key. A kid holding
  `LicenceKeys.Placeholder`, or any key that is not 32 bytes, verifies nothing. Ed25519 is `BouncyCastle.Cryptography`
  (managed, no native library). `FORGE_LICENCE_DEV_KEYS=kid=base64url;...` adds keys only in a Debug build of
  Forge.Core or when `FORGE_HUB_INSTANCE` is set, never under a built-in kid, and a licence verified only by a dev key
  is never written into the real `%LOCALAPPDATA%\AutomationForge` (only into a `FORGE_DATA_DIR`).
- **Words.** `LicenceWords.Line`: "Licensed · bought 20 Nov 2026", "Test licence"; "Offline, 7 days left", "Running as
  Lite until you are online", "Not licensed: this runs as Lite" and "Sign in to get Full back" only for a product whose
  catalogue entry has `freeTierLive: true` or whose offer has a tier (SkinForge and TerrainForge, since beta.7), and the
  last of them only for a copy installed here. Settings → LICENCE: account, what it covers, last refreshed,
  valid offline until, key, and Restore licence.
- **Screens.** `Forge.Hub.Snapshots.exe <out dir> licence` (headless, throwaway key). A real window against a fake API:
  `dotnet run --project tools/licence-fake-server -- --port 8791 --data D:\UNREAL\ColonyDownloads\hub-lictest-data`
  prints the variables for a dev instance (it writes a fake sign-in into that folder and refuses the real one); its
  modes (`ok empty grace expired other badsig off 401 429 500`) switch with `GET /_mode/<mode>`.

### The licence file: a contract for paid plugins

**Path.** `%LOCALAPPDATA%\AutomationForge\licence.json` (`forge licence path` prints it; under `FORGE_DATA_DIR` it is
in that folder). Written by Kovati Hub, by the Automation Forge Hub from 0.4.5 and by `forge`; plugins only read it. It is replaced through a temporary file and a
move: read it whole and close it at once (a reader holding it open blocks the replace; the Hub retries for half a second
and keeps the old file).

**Format.** Exactly what `GET {api}/licence` returned, byte for byte:

    { "format": "kovati-licence", "v": 1, "kid": "k1", "payload": "<base64url>", "sig": "<base64url>" }

`payload` decodes to UTF-8 JSON:

    { "v": 1, "iss": "kovati", "sub": "<32 hex>", "issuedAt": "<RFC 3339 UTC>", "offlineUntil": "<issuedAt + 30 days>",
      "products": { "<pluginId>": { "how": "bought|granted|fab|pro|test", "since": "<RFC 3339 UTC>", "maxMajor": 1 } },
      "test": false }

`products` lists only paid products the account is licensed for (a plugin claimed free in a preview is not listed);
plugin ids compare without case. `sub` is the first 32 hex digits of SHA-256(`"kovati-licence:" + uid`), never the uid.
Unknown fields are ignored.

**Verify.** 1. `format == "kovati-licence"` and `v == 1`. 2. Look up `kid` in the plugin's own built-in table of public
keys (raw 32-byte Ed25519, base64url; `k1` = `NfOKjVJCzXOHKoc6EW24UqZzIYQ6HRJ-eoMysFYm76g`); an unknown kid fails.
3. Base64url-decode `payload` and `sig` (64 bytes); verify Ed25519 over the **decoded payload bytes**, never a
re-serialised copy. 4. Parse the payload: `v == 1`, `iss == "kovati"`.

**The 30-day rule.** Valid while `issuedAt - 15 min <= now < min(offlineUntil, issuedAt + 30 days)`. A clock earlier
than `issuedAt - 15 min` is not valid (it needs a refresh; it is never valid forever). From day 23 after `issuedAt`
show a quiet "offline, N days left". A product counts as licensed when it is listed, the licence is valid, and its
major version is at most `maxMajor`. Otherwise it runs as its free tier (Lite, or trial without export) and nothing
breaks. A plugin that is not signed in does not need the account: the file is the whole answer.

**Refresh from a plugin.** When the file is missing or more than a day old and the Hub may not be running, run the
installed `forge licence refresh` (`--json` prints `{ outcome, exitCode, path, message }`), then read the file again:

| Exit | Meaning | The file |
|---|---|---|
| 0 | A current licence is on disk (fetched now, or the same one again) | read it |
| 4 | Not signed in, or the account was refused (401/403) | removed, or never there |
| 5 | Not now: offline, rate limited (Retry-After), server trouble, the file was held open, the account's email is not confirmed yet | as it was |
| 7 | The answer did not verify, or was for another account | as it was |
| 8 | Licences are not switched on at Kovati yet | as it was |

`forge licence [--json]` shows the state; `forge login` fetches a licence, `forge logout` removes it.

## 0.5.0-beta.7: the free tier of a paid tool (20 November 2026)

TerrainForge 0.2.0 and SkinForge 0.4.0 are paid, with a free Lite tier in the same build. The account API says so
(`functions/src/freetier.ts` in the website repository): `GET catalogue` gives each paid plugin `tier`
(`lite` | `trial` | null), `tierSince` and per build `freeTier`; `GET me` gives `licensed` (the paid plugins held by a
licensed route: bought, gifted, Fab, a tester grant; a preview claim is not one); `POST download` serves a free-tier
build to anyone signed in and answers `freeTier`, and below the floor answers 403 `needs-licence` with a sentence.

- **The rule** (`Forge.Core/Catalogue/FreeTiers.cs`). A paid plugin is installable when the account holds it licensed,
  or when its offer has a tier and the build has `freeTier: true` (a build the offer does not list is judged against
  `tierSince`, plain x.y.z only). Not licensed, the planner takes the newest free-tier build for the engine, never one
  below the floor, and marks it (`PlanItem.FreeTier`); licensed, the newest, as before. Every build here below the floor:
  "Version 0.1.0 of TerrainForge needs a licence. The free Lite tier starts with 0.2.0." Without the fields (an older
  API, the account catalogue not read yet) nothing changes: a paid plugin installs only when the account holds it.
  `PlanInputs.Licensed` is GET me `licensed` plus what the licence on this computer lists as current; null when the API
  did not say (then holding it counts). `PlanInputs.Offers` is the account catalogue.
- **The screens.** Product page: "Install Lite" (or "Install trial") with "Buy Full · $99.99" beside it (the store page,
  as Add to cart opens it); chips FREE TIER before, LITE after; installed, "Not licensed: this runs as Lite" from the
  licence. The main button narrows to 140 px when Buy Full stands beside it, so both fit side by side at the window's
  1040 px minimum. A track or a project's "Not in this project" installs it with the rest, marked LITE ("Install
  Lite" on the project row). OWNED and "On your account" only for a product held in full. A licence refresh (Check
  now, sign-in, the daily one) rebuilds the rows: a purchase makes the same install Full, with no reinstall. Check now
  also reads the account catalogue again (it is otherwise kept a day). A 403 `needs-licence` shows its sentence as it
  is. A plugin `includedWith` another, not held, says "Comes with MeshForge Garment" and is never offered on its own
  (no such product is in the catalogue yet; Components shows "comes with …").
- **The CLI.** `forge install TerrainForge` and `install --track` take the free-tier build and say "installs as Lite";
  the dry run marks the line "Lite (not licensed; Full once bought, no reinstall)".
- **The bundled catalogue** is the website's `feature/lite-on-sale` output (`freeTierLive: true` for skinforge and
  terrainforge). The Hub works with the older catalogue too: an offer with a tier makes the free tier live on its own.
- **Screens.** `Forge.Hub.Snapshots.exe <out dir> freetier`: the product page not installed, installed as Lite and
  licensed, at 1180 and 1040 px, and the worldbuilding track.

What an older Hub does with these products (0.5.0-beta.6 and before, and 0.4.4): it reads neither `tier` nor
`licensed`, so for an account that does not hold TerrainForge or SkinForge the tool stays paid ("Add to cart" in the
v2 betas; "paid · not on your account" with Buy in 0.4.4) and nothing installs. Beta 4 to 6 with the new catalogue also show the price
chip "Free tier" and, for an installed copy the licence does not list, "Not licensed: this runs as Lite". A preview
claim holder still installs with an older Hub: it asks for the newest build, which is at or above the floor, and gets
it as Lite. A build below the floor is refused with the server's sentence.

Release notes (the pre-release page, the form of betas 5 and 6):

    TerrainForge and SkinForge now have a free Lite tier, and the Hub installs it. Signed in, a paid tool with a free
    tier shows Install Lite, with Buy Full beside it. In a track or a project it installs with the rest, marked Lite.
    Buy Full and the next licence refresh (Check now, or the daily one) makes the same copy Full, with no reinstall.
    A gifted tool now says Licensed · gifted.

    Beta: installs beside the Automation Forge Hub and does not touch it.

## 0.5.0-beta.8: what Hub 0.4.5 has, and ready for accounts that must confirm their email (22 December 2026)

Two parts: the account API and the email words (11 December), and everything the stable Hub 0.4.5 got that beta.7 did
not have (22 December).

### The engine it opens on

With a newer Unreal Engine installed than the tools are built for (5.9 beside 5.8, while every build is for 5.8), the
window opened on the newer one and there was nothing to install.

- **The window** (`EngineChoice.Default` and `OpeningEngine` in `Forge.Core/Catalogue/EngineChoice.cs`,
  `MainViewModel.ChooseEngine`). The first list of tools moves the window to the newest installed engine that at least
  one tool has a build for on the channel; when none has, the newest engine. Once per start: a build that comes out
  later does not move a window somebody is using.
- **What stays.** `--engine`, the target remembered from last time (`hub-state.json` `lastTarget`, an engine or a
  project), and anything picked while the list was loading.
- **What is remembered.** Only what a person picks, or installs a track into. The Hub's own choice is never saved, so
  the day the tools are built for the newer engine the window opens there. Update, Remove and Install on one project's
  page borrow the target for that run and no longer save it.
- **A remembered project is chosen again at start.** Up to beta.7 it was in `hub-state.json`, but the window opened on
  an engine.
- **`forge`** (`EngineChoice.ForCommandLine`). `list`, `install`, `install --track`, `update`, `uninstall` and `migrate`
  take the same engine when neither `--engine` nor `--project` is given, and say so when a newer one was passed over:
  "There are no Kovati builds for UE 5.9 yet, so this uses UE 5.8.4. Name another engine with --engine." (stderr).
  `uninstall` and `migrate` read the list of tools kept on this machine, never the network; without one, the newest
  engine. A project keeps its own engine.
- **What a tool says there.** "Everything on this machine": "built for Unreal Engine 5.8" and "not built for Unreal
  Engine 5.9 yet", where it said "no release yet" and "not released". `forge list`: "UE 5.8 only". `forge install`:
  "skipped: X has no stable release for UE 5.9; it is built for UE 5.8". It no longer offers a paid tool for sale when
  all that is missing is a build (`FreeTiers.NeedsBuying`); such a run exits 0, where it was 5.

### The licence and paid tools

- **Offline, a bought tool stays Full** (`FreeTiers.LicensedNow`). When Kovati cannot be reached, what the licence on
  this computer lists counts, in the window and in `forge`. It could show Lite, with Buy Full beside it.
- **A purchase is seen at once** (`LoadOwnedAsync`, `FreeTiers.PaidHeld` and `Bought`). A paid tool on the account that
  was not there at the last read fetches the licence, so the page and the plugin agree. A first read has nothing to
  compare with; there the licence on this computer is compared instead (below).
- **Asked for, always fetched.** The tray's Check for updates now and Settings' Check now fetch the licence whatever its
  age. The 15-minute check keeps the 20-hour rule.
- **When the licence line shows** (`FreeTiers.ShowsLicenceLine`). Not for a tool that is not installed when every build
  for the engine is older than its first Lite version, and "Sign in to get Full back" only for a copy installed here.
- **Asked too often** says that (`LicenceWords.RefreshLine`), not "Could not reach Kovati".
- **"Everything on this machine"**: a Lite copy is never offered an older build as an update, and a tool held only by a
  preview claim whose builds here need a licence says "paid · needs a licence".
- **`account-catalogue.json`** (prices and offers, shared with the Automation Forge Hub) is written whole. While another
  program holds the file, the answer still counts for this run.
- **Tests.** `EngineChoiceTests`, `Parity045FixTests`, `AccountCatalogueCacheTests`. `Parity045GapTests` keeps what
  beta.7 did in two of these cases.

### The account API, and an email that is not confirmed

The website can make a new email-and-password account confirm its address before it can use the site, the Hub or a
download. **That rule is on since 22 December 2026**: the document `accountPolicy/passwordVerification` in the live
database holds the `cutoff`. The account API refuses such an account with 403 `email-verification-required`, and the
database rules refuse its direct reads. Accounts made before the cutoff, and Google and GitHub sign-ins, are never asked.

- **Ownership comes from `GET me`** (`Forge.Core/Entitlements/FirebaseEntitlements.cs`). Betas 1 to 7 and 0.4.4 read
  `users/{uid}` straight from the database. Now `OwnedAsync` asks the account API, and the same answer gives `licensed`,
  so the account is asked once where it was asked twice. `ParseOwned` reads `entitlements`; a plugin the manifest no
  longer lists is not in it, which is what the website shows too.
- **The refusal in words.** `EmailVerificationRequired` and `ConfirmEmailMessage`: "Confirm your email first: open the
  link we sent you, or sign in at https://app.kovati.dev to send it again. Then try again here." It is the account
  line in Settings, the install error (`InstallErrors.Describe`), and what `forge whoami`, `claim` and `install` print.
  The account's list is emptied beside it, never left from before.
- **Confirmed, and let in without signing out.** The ID token carries "confirmed", and a token issued before the link
  was opened does not. On this refusal the token is dropped and the call made once more with a new one; a second
  refusal is final. So: confirm in the browser, press Check now (or run the command again).
- **A bar above every page** (`MainViewModel.NeedsEmailConfirm`, `MainWindow.axaml`). While the account API answers
  this refusal, an amber bar under the top bar says "Confirm your email to install tools. Open the link we sent you,
  then come back here.", with **Open the account site** and **I have confirmed** (`EmailConfirmedCommand`: asks the
  account again with a new token and says the result in the status line). It goes when the account is let in or
  signed out. The connect page already refuses an unconfirmed account, so this is for a Hub that was signed in before
  the rule reached its account.
- **Sign-in that timed out** (`Handshake.TimedOutMessage`, Hub and `forge login`): "Sign-in timed out; nothing changed.
  If you were confirming your email, finish that in the browser, then sign in here again." The connect page hands the
  session over only after the account is confirmed, so the five minutes can pass there.
- **The licence.** `GET licence` answers the same 403. It is its own outcome, `LicenceFetchOutcome.EmailNotConfirmed`:
  the licence file stays as it was (a 401, or any other 403, still removes it), the automatic check waits an hour
  like after server trouble, and the Hub and `forge licence refresh` say the same sentence (exit 5, "not now").
- **Tests.** `AccountAccessTests` (8): one answer for owned and licensed, the refusal and its single retry, the
  unlock with the next token, claim refused the same way, other refusals unchanged, signed out asks nobody. One more
  case in `LicenceTests`: the refusal keeps the stored licence.
  `FirebaseEntitlements(http, account)` holds a session in memory only, so no test touches the sign-in on the computer.

What an older Hub does once the rule is on (betas 1 to 7, and 0.4.4): for a new unconfirmed account its database read is
refused, and it shows "Response status code does not indicate success: 403 (Forbidden)" where the account's tools would be; claims and
downloads show the API's sentence. Nothing installs, which is the rule; only the wording is poor. Every other account
is untouched. Ship the website and its rules first, then this beta, then switch the rule on.

### Signing out while something loads, and the shared sign-in file

- **An answer for an account that is no longer signed in is dropped** (`FirebaseEntitlements.IsCurrent`,
  `LicenceService.IsCurrent`, `MainViewModel.LoadOwnedAsync`). Signing out during the profile lookup ended the Hub with
  a NullReferenceException; during `GET me` it left the old account's tools, or the email bar, on a signed-out window. An
  ID token is kept with the session it was asked for, so the next account never uses the one before.
- **`account.bin` is written whole and read again for a moment when it is busy** (`AuthState`). A licence is removed
  only when there is no sign-in on this computer, never because the file could not be read (`AuthState.Exists`).
  Hub 0.4.5 still writes the file in place and still removes the licence in that case.
- **"I have confirmed" says "Email confirmed" only when the account answered** (`AccountReads`). Offline or 5xx: "Could
  not reach Kovati. Try again in a moment.", and the bar stays.
- **Bought while the Hub was closed** (`FreeTiers.MissingFromLicence`). A tool the account holds licensed and the licence
  here does not list fetches the licence, once per run for each tool.
- **A track page** works out its ticks again for another target, unless the person ticked something there. **Changing the
  channel** chooses the engine again when the Hub had chosen it itself (`OpeningEngine.ChooseForChannel`).
- **`forge uninstall` and `forge update`** name the target they looked at, and uninstall the engine that has the plugin.
- **Known and left**: beta.7 could save its own choice of engine as the remembered one (Update, Remove or Install on a
  project's page). It cannot be told from a person's, so it stays until another one is picked; the release notes say so.
- **Tests.** `SignInOnDiskTests`, and cases in `LicenceTests` and `EngineChoiceTests`.

Release notes (the pre-release page):

    The Hub opens on an Unreal Engine it has tools for. With a newer engine installed than the tools are built for, it
    opened on that one and there was nothing to install. The engine or project you pick yourself stays, and is chosen
    again the next time you open the Hub. If it still opens on an engine without tools, pick the other one once. The forge
    command line uses the same engine when you do not name one. A tool without a build for your engine says which engine it
    is built for, and a track page ticks its tools again when you change where to install.

    A tool you bought stays Full in the Hub when it cannot reach Kovati. It could show Lite, with Buy Full beside it, until
    you were back online. After you buy a tool, the Hub fetches your licence as soon as it sees the purchase, also when you
    bought it while the Hub was closed. Check for updates now in the tray and Check now in Settings fetch it too.

    Signing out while the Hub was still loading your account could close the Hub, or leave the old account's tools on
    screen. It no longer does. The Hub also no longer removes your licence when the file with your sign-in is busy for a
    moment.

    A new account made with email and password confirms its address before it can be used. If yours still has to, a bar at the top of the window says so, with a button to the account site, where an older beta shows 403 (Forbidden). Accounts from before 22 December 2026, and Google and GitHub sign-ins, are not asked. Open the link we sent you, press
    I have confirmed, and you are in, with no need to sign out.

    Beta: installs beside the Automation Forge Hub, which keeps working. Both use the same sign-in, licence and list of
    installed tools. To sign out or switch accounts, quit the other Hub first.

## 0.5.0-beta.9: what works together is updated together (22 December 2026)

MeshForgeCloud 0.6.0 and MeshForgeToolset 0.3.3, released on 22 December 2026, do not load with MeshForge 0.3.4. The
manifest names dependencies without a minimum version, and up to beta.8 a row's update changed only that row, so a person
could end up with an editor that stops at start. No tag `kovati-hub-v0.5.0-beta.9` exists yet.

### One update, everything that must change with it

- **The rule is one pure function** (`Forge.Core/Catalogue/UpdateRun.cs`, `UpdateRun.For`). Whatever is asked for brings
  the manifest closure (an older dependency is updated, a missing one installed) and every installed plugin that needs
  something that changes and has an update waiting, until nothing more follows. Dependencies first.
- **Where it applies.** Every install and update of the window goes through `MainViewModel.RunAsync`, which asks it:
  Library (Updates and Installed), a project's page, a product page and its cards, "Everything on this machine", Update
  all. A track (`TrackPlanner.Plan`, step 9) asks it for its plan, so a track page, "Update to ..." on one of its rows and
  `forge install --track` do too. `forge install` and `forge update` use it directly.
- **What holds an update back, always said** (`HoldReason`). Something it needs is pinned at an older version; is not on
  the account, or its newest build needs a licence (a Lite copy follows the same rule as before); has no build for this
  engine; or, for a project, comes older from the engine or a copy of the project's own. Only what needs it stays; the rest
  of the run goes on. Asking for a pinned component by name still updates it.
- **A pinned plugin that needs what changes stays**, and the Hub names it: "If Unreal does not start, unpin and update it."
- **A failure** (`RunGuard`, also in the elevated helper). What needs a component that failed is held back. When a
  component changed and one that needs it failed, the last line says so: "Update again before you open Unreal."
- **Labs.** Update all still leaves Labs tools alone, except one that needs a tool being updated: its old build was made
  for the old one. The tip on Update all names it.
- **Where it is said before the press**: under the row in Library, on the project's page and on "Everything on this
  machine", under the button on a product page, and in a track's component list (UPDATED WITH THEM).
- **`forge`**: "also: MeshForge 0.3.4 -> 0.4.0", "held back: X - it needs ...". Exit codes: 1 a failure, or a project
  that waits on its engine, or something you named that waits for a pinned one; 5 something that needs an account or a
  licence; 0 when a pin (`forge update`) or a missing build explains it.
  `forge update` also uses the Lite build an account may have, where it asked for the newest and failed; for a project
  it takes the project's engine, not the one in the receipt; and "in use by Unreal Editor" no longer ends the run.
- **Projects on that engine** are not written when the engine is updated. A project with its own MeshForgeCloud on an
  engine's MeshForge is named after the run, in the window and by `forge` (`UpdateRun.ProjectsLeftBehind`, from the
  receipts): "Game has its own MeshForge Cloud engine, made for the older version. Update it there before you open Game."
- **Tests.** `UpdateRunTests`.

A second pass before the build changed this:

- **A plugin that is current still brings what it needs** when that is older or missing: the mix beta.8 could leave.
- **`forge install X`** no longer updates a pinned plugin that X needs; it holds X back and exits 1, as the window does.
- **`forge` in a project** counts the copies in Plugins\AutomationForge without a receipt here (a teammate committed
  them), as the window does. Before, `forge install MeshForge` left such a MeshForgeCloud at its old version.
- **Cancel, Ctrl+C or a timeout halfway** says what was left at the older version (`RunGuard.Stopped`); a timeout in
  `forge` or the elevated helper no longer ends the run without a word. A package with two folders is a failed install,
  not a crash.
- **A track's last line** counted one component short when the account answered at once ("2 of 3 components", "partly on
  this computer"): the panel now waits for every event. This was in beta.8 too.
- **The tip on Update all** does not count a tool that has to wait. A pinned component in a plan shows its own version.
- **`forge logout`** with `account.bin` held open says it could not sign out, not "not signed in".

### Carried over from Hub 0.4.6 (stable commit a4c1fc5)

- **Sign out while another program has `account.bin` open** (`AuthState.Clear`, `FirebaseEntitlements.SignOut`): tried for
  half a second, then it says so and changes nothing. It could end the Hub.
- **No licence on this computer** (`FreeTiers.MissingFromLicence`): what the account holds licensed fetches it. The normal
  check waits an hour after "email not confirmed".
- **One licence request at start** (`MainViewModel.FetchLicenceForAsync`): a purchase waits for a fetch under way.
- **A token answer that is not JSON** (the sign-in page of a hotel network) counts as "could not reach Kovati".
- **The window shown again from the tray** reads the account, at most once a minute, and says nothing when offline
  (`MainViewModel.Reopened`).
- **`forge licence refresh`** keeps the licence when `account.bin` is busy, and exits 5. `forge logout` exits 1 when it
  could not sign out.

Release notes (the pre-release page):

    Updating one tool now updates what has to change with it. Today's MeshForge Cloud 0.6.0 and MeshForge agent
    access 0.3.3 do not load with the older MeshForge 0.3.4, and the last beta could update one of them alone.
    Unreal could then stop at start.

    From this version an update, anywhere in the Hub or with forge, also updates the tools it needs and the
    installed tools that need it, on the same engine or project. The page says what else will be updated.

    If something it needs has to stay, because you pinned it, because your account cannot have it, or because the
    project takes it from its engine, the Hub leaves the tool as it is and says why. If a download fails, nothing
    that needs it is updated.

    If you already have such a mix, close Unreal, open Library, and press Update on MeshForge.

    Also fixed:
    - Sign out works when another program is using the sign-in file. If it cannot, it says so, and you stay signed
    in.
    - The Hub fetches your licence when there is none on this computer, for example right after you confirm your
    email.
    - Opening the window from the tray checks your account again, so a tool you just bought shows up.
    - A network that answers with its own sign-in page no longer looks like your sign-in ended.

    Beta: installs beside the Automation Forge Hub, which keeps working.

## Run it beside the installed Hub

    git -C C:\UNREAL\AutomationForge switch hub-v2
    dotnet build C:\UNREAL\AutomationForge\Forge.sln
    $env:FORGE_HUB_INSTANCE = 'v2'                                   # its own mutex and events: the installed Hub is left alone
    $env:FORGE_DATA_DIR = 'D:\UNREAL\ColonyDownloads\hub-v2-data'    # a throwaway data folder: signed out, no receipts
    $env:FORGE_MEDIA_URL = 'C:\UNREAL\AutomationForge-website\v2\public'   # optional: the products' interface shots
    & C:\UNREAL\AutomationForge\src\Forge.Hub\bin\Debug\net9.0-windows10.0.17763.0\AutomationForgeHub.exe

Quit it from its tray icon, or with the same `FORGE_HUB_INSTANCE`: `AutomationForgeHub.exe --quit`. Never run
`--quit` without `FORGE_HUB_INSTANCE`: a bare one asks the installed beta (`Local\KovatiHub`) to quit.
A build from source is still `AutomationForgeHub.exe` (the assembly keeps its name for the `avares://` resources);
only `tools/publish.ps1` renames the published program file to `KovatiHub.exe`.
Leave `FORGE_DATA_DIR` out to see your real receipts and sign-in (it then writes `hub-state.json` beside them; an
older Hub ignores that file). `FORGE_ENGINES=<folder>` limits it to one engine folder, e.g. a throwaway one.

Other switches for local work: `FORGE_CATALOGUE=<file>`, `FORGE_MANIFEST_URL=<file>`, `FORGE_RELEASES_API=off`,
`FORGE_HUB_SNAPSHOT=<file.png>` (draws the window itself into a PNG eight seconds after it opens).

## The beta beside the Automation Forge Hub (0.5.0-beta.1, 19 November 2026)

v2 ships as **Kovati Hub (beta)**, installed beside the Automation Forge Hub 0.4.x, which keeps working. Every name
the two could share is the beta's own, in `src/Forge.Core/HubIdentity.cs` (and its copy in the installer):

| | Automation Forge Hub 0.4.x | Kovati Hub (beta) |
|---|---|---|
| Installer AppId | `{4F0B9C7E-2A6D-4B1F-9E3C-7D5A1F0C8B21}` | `{E13BC642-3BBA-4D78-88D9-8D3767887CAE}` |
| Folder | `%LOCALAPPDATA%\Programs\Automation Forge` | `%LOCALAPPDATA%\Programs\Kovati Hub` |
| Program file (what each installer closes) | `AutomationForgeHub.exe` | `KovatiHub.exe` |
| Mutex, Show and Quit events | `Local\AutomationForgeHub` | `Local\KovatiHub` (+ `.<FORGE_HUB_INSTANCE>`) |
| Start with Windows (HKCU Run value) | `AutomationForge`, on by default | `KovatiHub`, off by default |
| forge on PATH | added by default | not added unless ticked |
| Release tags, installer asset | `v<semver>`, `AutomationForge-Setup.exe` | `kovati-hub-v<semver>`, `KovatiHub-Setup.exe` |
| Start menu | Automation Forge | Kovati Hub (beta) |
| Toasts (the toolkit keys them by program path) | its path, "Automation Forge" | its path, "Kovati Hub (beta)" |
| Beta-only files in the shared data folder | | `kovati-hub-notified.json`, `kovati-hub-releases.*`, `kovati-hub-elevated.log`, `hub-state.json` |

Shared on purpose: `%LOCALAPPDATA%\AutomationForge` (receipts, sign-in, licence, settings, caches) and the engines.
Signing out removes the sign-in and the licence for both, but a Hub that is running keeps its session in memory and can
write it back on Check now: quit the other one before signing out or switching accounts.
`installed.json` is changed by reading it again under a lock file and writing it atomically; `settings.json` gets
only the fields this Hub changed. A 0.4.x Hub reads the same release list and skips `kovati-hub-v*` tags (its
`SemVer.TryParse` refuses them; `BetaSideBySideTests`).

A beta release must be a GitHub **pre-release, not latest**: the website's download buttons use
`releases/latest/download/AutomationForge-Setup.exe`. Never tag this branch `v*` (release.yml would build it as a
0.4.x-line release).

    tools/publish.ps1 -OutDir D:\UNREAL\ColonyDownloads\hub-beta    # KovatiHub-Setup.exe, KovatiHub-win-x64.zip, forge-win-x64.zip

"Check now" (gear menu, account menu, Library, Components) refreshes the manifest and releases, the catalogue,
the account's profile and what it owns, and the Hub's own releases, and ends on "Checked HH:mm"; the footer always
shows when the Hub last looked.

## Checks

    dotnet test tests/Forge.Core.Tests                               # planner, catalogue, checklist, updates, hub-state
    src/forge/bin/Debug/net9.0/forge.exe install --track animation --dry-run [--agents]
    dotnet run --project tests/Forge.Hub.Snapshots -- <out dir> screens   # every screen, headless, from fixed data

## 0.5.0-beta.10: Purchase to update (30 December 2026)

MotionForge Quality was free up to 0.1.2 and is paid from 0.2.0. Whoever added it while it was free keeps the free
versions; the account service serves those and refuses the paid ones (catalogue `freeVersions`). Up to beta.9 the Hub
still offered 0.2.0 as an update. No tag `kovati-hub-v0.5.0-beta.10` exists yet.

- **Access** (`FreeTiers.AccessOf`): a paid plugin without a free tier, held without a licence, is `KeepsFree`: its
  newest free version is the build it gets. Held by nobody, a copy on this computer is `NotOwned`, no longer `Full`. When
  the account service did not say how it is held (offline), everything is as before.
- **Words**: "Purchase to update" and one line that says why, on the product page, the poster, the track page, the
  library, Components and the project card. It opens the store, it is no part of "Update all" or of the count, and no
  notice is sent about it.
- **Agent access waits with its tool** (`FreeTiers.WaitsFor`): "Updates with MotionForge Quality".
- **The price chip** says Paid when the list of releases does, also when the catalogue in the Hub is older.
- `forge list`, `install` and `update` follow the same rules.

Release notes (the pre-release page):

    A newer version you would have to buy first is no longer offered as an update. The button says Purchase to update,
    opens the store, and the line under it says why. A plugin you added while it was free stays yours in its free version.

    Beta: installs beside the Automation Forge Hub, which keeps working. Both use the same sign-in, licence and list of
    installed tools. To sign out or switch accounts, quit the other Hub first.
