# Desktop Hub handoff

Companion change for [website/`fix/kovati-account-checkout`](https://github.com/AutomationForgeHQ/website/tree/fix/kovati-account-checkout), with full scope and rollout checklist in its `docs/kovati-account-checkout-handoff.md`.

The desktop Hub/CLI shared ownership read now goes through GET /me, so it sees the same verification result as the site and downloads. On a verification refusal it refreshes the Firebase ID token once; this lets a user who has already clicked the link get unstuck without signing out. If the browser pairing times out while awaiting confirmation, start sign-in again after confirming. No change to how passwords or refresh tokens are stored.

Reviewer: build the Hub and CLI with the repository toolchain. Test installed legacy and new versions with pre-cutoff and fresh accounts, real Google/GitHub, email confirmation on a different device, and first install after confirmation. Deploy/activate the website API/rules as described in the companion branch before requiring the new flow. Do not publish a tag or installer as part of review.
