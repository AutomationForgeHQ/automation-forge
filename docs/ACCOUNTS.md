# Accounts

One account, three surfaces: the account site, the hub, and the `forge`
command line. **Nothing installs without it.** A plugin is added to your
account, and the hub installs what the account holds.

- A **free** plugin is added with one click, on the site or by the hub's
  *Install* itself, the first time.
- A **paid** plugin is bought on the account site. TerrainForge and SkinForge
  also have a free tier, **Lite**: any signed-in account can install it without
  buying, and it is not added to the account.
- Once a plugin is on the account, it is *yours* everywhere: the site says so,
  the hub shows *Install*, `forge whoami` lists it. The one exception is
  TerrainForge added free during its preview: it runs as Lite until you buy it.

## Creating an account

Go to **https://app.kovati.dev** and pick one:

- **Continue with Google** or **Continue with GitHub** — a normal OAuth pop-up;
  nothing to type. The account takes the name and photo from there.
- **Email and password** — type both, press *No account yet? Create one.*, then
  *Create the account*. Eight characters at least. *Forgot the password?* sends
  a reset link. We mail a link to confirm the address: open it when it arrives.
  An account that has to confirm before it can install is told so: the browser
  shows *Confirm your address* with a button *I've confirmed*, the hub shows a
  bar at the top with *I have confirmed*, and `forge` says *Confirm your email
  first*. Open the link, then press the button; there is no need to sign out.
  Google and GitHub sign-ins are never asked. If the hub's sign-in timed out while
  you were confirming, finish in the browser and start Sign in again in the hub.

Whichever you use first is your account; signing in later with the same email
through a different provider joins it to the same account.

## What you see there

- **Overview** — what you own, what is new, your last orders.
- **Library** — everything on the account, with its newest build. The hub
  installs all of it; a ZIP can be downloaded here by hand as well.
- **Store** — every tool with its price. A free one is added in one click, a
  paid one is bought. Adding a toolset adds the free plugins it depends on too.
- **Orders** — what was bought, with its receipt.
- **Settings** — name, email, how you sign in, since when, the account id, and
  *Sign out*.

The hub installer and the command line are at
[app.kovati.dev/downloads](https://app.kovati.dev/downloads/).

## Signing the hub in

In the hub, top right: **Sign in.** The browser opens the account site — sign
in there if you are not already — and asks *Sign the hub in as …?* Say **Yes,
connect it.** The browser shows *Connected*, the hub is signed in, and the tab
can be closed. Your photo (or a person glyph) replaces the button; click it for
**Account** — name, email, what is on the account, *Manage on the web* — or
**Sign out**.

Signed out, every row with a build says *Sign in* and that button starts the sign-in.
Signed in, a row says one of:

| Row | Meaning |
|---|---|
| **Add & install** | free, not on your account yet — one click adds it and installs it |
| **Install** | on your account, not installed here |
| **Install Lite** and **Buy Full** | paid with a free tier (TerrainForge, SkinForge), not bought — *Install Lite* installs it free, *Buy Full* opens the account site at that plugin |
| **Buy** | paid without a free tier, not on your account — opens the account site at that plugin |
| **Update** / **Installed** | as before |
| **—** | no build for the engine picked at the top; the row says which one it has, *available for UE 5.8* |

A paid plugin you bought, or one with a free tier, also says where its licence
stands, such as *Licensed · bought 20 Nov 2026* or *Not licensed: this runs as
Lite*. If a tool you bought still says Lite, press *Restore licence* beside that
line.

*Install set* installs every free member, every paid member you bought, and, as
Lite, every other paid member with a free tier. It says which paid ones it left
out.

The same for the command line:

```
forge login              opens the browser; finishes when you say yes there
forge login --no-browser prints the link instead (remote sessions)
forge whoami             who this machine is signed in as, and what the account holds
forge list               every plugin: yours · free · paid, with what is installed
forge claim <set|plugin> add free plugins to the account without installing them
forge install <set>      adds free plugins to the account as it goes; installs Lite where a paid one has it; names the paid ones it cannot
forge licence            the licence on this machine: which paid plugins it covers, until when
forge licence refresh    fetch it now, for example after buying a plugin
forge logout             forget the sign-in kept on this machine, and its licence
```

Exit codes: `2` what you asked for is not there — a mistyped `--project`,
an engine that is not installed, an unknown plugin; `4` not signed in, or the
account service could not answer; `5` something in the request is paid, has no
free tier and is not on the account (the rest was installed).
`forge licence refresh` has its own codes, listed in the
[root README](../README.md#the-hub-and-the-cli).

The hub and the CLI share the sign-in: sign in with one and the other knows.

## The licence for paid plugins

TerrainForge and SkinForge are one build with two tiers: **Lite** without a
licence, **Full** with one. The licence is a signed file,
`%LOCALAPPDATA%\AutomationForge\licence.json`, that lists the paid plugins you
bought or were given. TerrainForge added free during its preview is not one of
them: it runs as Lite until you buy it. The hub fetches the licence when you sign
in, once a day while it runs in the tray, when you press *Refresh*, and as soon
as it sees a purchase on your account.

The licence works for 30 days without a connection. After that these plugins run
as Lite until the hub has been online again. Signing out removes the licence, so
they run as Lite until you sign in.

When you buy Full, the copy you have becomes Full with no reinstall. If it still
says Lite, check that the hub is signed in to the account you bought with and
press *Refresh*.

## How it works

No password ever passes through the desktop. The hub (or `forge`) listens on a
loopback port, opens `/connect/?port=…&state=…` on the account site, and waits.
When you say yes, the page posts your session — a refresh token, your id,
email, name and photo — to that port, and the hub answers by sending the
browser back to the *Connected* page. The one-time `state` ties the answer to
the request that asked for it; anything else is refused.

The session is kept in `%LOCALAPPDATA%\AutomationForge\account.bin`, protected
with Windows DPAPI under your Windows user. From it the hub mints an hour-long
ID token whenever it needs one, asks the account API what your account holds,
and asks it again for each download: the
API checks that the account may have that build — it holds the plugin, or the
build has a free Lite tier — and answers with a URL that lives for
a few minutes. The manifest's own URLs are where the API finds the package,
not where a client fetches it. Signing out deletes the sign-in and the licence
on this machine; the account site and other machines are untouched.

Providers are switched on for the project: Google, GitHub, email and password.
The project is Firebase `kovatidev` (`automation-forge-hq` until 2026-10-04); the account API is
`website/functions/` (its README has the routes); the site's public
configuration is in `website/account/.env`.

## Fab

None of our plugins is sold on Fab today, so there is no Fab purchase to link.
Paid plugins are bought on the account site, and the hub installs them.
Questions about an order go to support@kovati.dev.

## For developers

`FORGE_ACCOUNT_URL`, `FORGE_API_URL`, `FORGE_FIREBASE_EMULATOR`,
`FORGE_MANIFEST_URL` and `FORGE_DATA_DIR` point the
hub and CLI at the Firebase emulators and a scratch data directory, so a test
never touches the real sign-in. `website/functions/README.md` shows the set.
