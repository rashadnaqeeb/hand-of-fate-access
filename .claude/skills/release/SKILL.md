---
name: release
description: Cut a mod release - bump the version, roll the changelog, build, test, package the zip, build and validate loadstone-release.json for the Loadstone mod manager, tag, publish the GitHub release with both files attached, and confirm both assets are on it. The argument is the new version number, e.g. /release 1.2.0.
argument-hint: <version>
disable-model-invocation: true
---

# Cut a release

The argument is the new semantic version, plain `X.Y.Z` (e.g. `1.2.0`), used everywhere below. The git tag and zip name prefix it with `v`. Stop immediately with a clear message if the argument is missing or not three dot-separated numbers.

A release has two assets, and players need both: `HandOfFateAccess-v<version>.zip` (the mod, extracted into the game folder) and `loadstone-release.json` (what the Loadstone mod manager reads to install, update and uninstall that zip; without it Loadstone cannot install the release). The release is not done until both are on the GitHub release.

Where each step runs: the build steps (`release.ps1`, `build.ps1`) are Windows PowerShell scripts. When this session runs on the Mac, run each one in the VM from the repo root with `vmps <script>.ps1 [args]` (the `parallels` skill); on Windows, run it directly. Everything else (`package-loadstone.sh`, git, `gh`) runs on the Mac. The repo folder is shared with the VM, so the zip the VM writes into `release/` is the same file the Mac packages and uploads.

## Preflight

Stop and report (publish nothing) if any of these fail:

1. Working tree is clean, on `main`, and in sync with `origin/main` (run `git fetch` first).
2. `gh auth status` shows a logged-in account.
3. Tag `v<version>` does not already exist locally or on origin.
4. The new version is greater than the current `<Version>` in `Directory.Build.props`.
5. The Loadstone checkout exists beside this repo (`../loadstone`, from github.com/bradjrenshaw/loadstone) or wherever `LOADSTONE_DIR` points, and `cargo` is on the PATH. `package-loadstone.sh` builds the Loadstone CLI there itself.

## Version bump

6. Set `<Version>` in `Directory.Build.props` to the new version. That file is the single source of truth: the build generates the `BepInPlugin` version constant from it, the spoken startup line ("Hand of Fate Access version X.Y.Z loaded") reads the assembly version at runtime, and `release.ps1` and `package-loadstone.sh` both read it. Edit nothing else for the version; in particular do not touch `Plugin.cs`.

## Changelog roll

7. In `CHANGELOG.md`, rename the `## Unreleased` heading to `## <version> - <today's date as YYYY-MM-DD>` and insert a fresh, empty `## Unreleased` heading above it.
8. If Unreleased had no entries AND the changelog already contains a previous version section, stop and ask the user: a release with no player-facing changes is probably a mistake. An empty Unreleased is expected only for the initial release (no prior version sections).

## Commit, build, package

9. Commit `Directory.Build.props` and `CHANGELOG.md` together with the message `Release v<version>` (plus the standard co-author line).
10. Run `release.ps1` (on the Mac: `vmps release.ps1`). It builds the plugin, runs the full offline test suite, and assembles the zip. Any build or test failure aborts the release: report it, fix nothing silently, publish nothing. The release commit can stay local while the failure is sorted out; do not push or tag.
11. Confirm `release/HandOfFateAccess-v<version>.zip` exists (the version in the zip name comes from the props file, so a mismatch means the bump did not take).

## Loadstone release manifest

Build and validate `loadstone-release.json` before tagging, so a packaging failure leaves nothing public.

12. Translate the release notes. Loadstone shows a release's notes before installing, in the player's language, and the project manifest (`loadstone-packages/hand-of-fate-access.json`) is translated, so the notes must be too. Take the bullet entries of this version's `CHANGELOG.md` section and translate them into every language the manifest's `description` carries other than `en`. Write each as `release/notes-v<version>/<lang>.md`, named by that exact language tag (`de.md`, `pt-BR.md`, `zh-Hans.md`, ...): the same bullets in the same order, one per entry, as plain Markdown with no heading. Translate the meaning for players rather than word for word, and use the names the manifest's own translations already use for the game and the mod. `release/` is gitignored, so these files are not committed.
13. Run `./package-loadstone.sh` from the repo root on the Mac. It reads the version from `Directory.Build.props` and:
    - checks that the zip holds `BepInEx/plugins/HandOfFateAccess.dll`, where the install expects it;
    - takes this version's `CHANGELOG.md` section as the English notes and the files from step 12 as the translations, and fails if any language is missing;
    - runs `loadstone package` to freeze the project manifest's install, launch and uninstall steps for this version and record the zip's name and sha256, writing `release/loadstone-release.json`;
    - runs `loadstone validate --scope loadstone-packages release/loadstone-release.json` and fails on any error or warning.

    Any failure stops the release before anything is published. If the zip is rebuilt after this step, run the script again, or the recorded hash no longer matches and Loadstone refuses the download.

## Tag and publish

14. `git tag v<version>`, then `git push origin main v<version>`.
15. Compose the GitHub release notes (template below) into a temporary file. These are the notes on the GitHub page, separate from the Loadstone notes built in step 13.
16. Publish, attaching both files:

    gh release create v<version> "release/HandOfFateAccess-v<version>.zip" release/loadstone-release.json --title "Hand of Fate Access v<version>" --notes-file <notes file>

## Verify the release

17. Confirm both assets are on the release and match what was packaged:

    gh release view v<version> --json assets --jq '.assets[] | .name + " " + .digest'

    The list must be exactly `HandOfFateAccess-v<version>.zip` and `loadstone-release.json`, and the zip's digest must be `sha256:` followed by the `sha256` recorded in `release/loadstone-release.json`. If `loadstone-release.json` is missing, attach it with `gh release upload v<version> release/loadstone-release.json` and check again. Never re-upload the zip under the same name: the manifest's hash pins the zip that was published.
18. Confirm Loadstone can reach it: `curl -sL https://github.com/rashadnaqeeb/hand-of-fate-access/releases/latest/download/loadstone-release.json` returns JSON with `"version": "<version>"` and an artifact named `HandOfFateAccess-v<version>.zip`.

## Deploy locally

19. Run `build.ps1 -NoBuild` (on the Mac: `vmps build.ps1 -NoBuild`) to copy the just-released binaries into the local game install. `release.ps1` already built them, so `-NoBuild` deploys exactly the bits that were published; the user's own game then runs the released version.
20. Verify the deployed `BepInEx\plugins\HandOfFateAccess.dll` in the game folder reports the new file version.

## Report

21. Report back: the release URL, the GitHub notes as published, the two assets and the zip's sha256, confirmation of the local deploy, and a reminder that the startup line now speaks the new version number.

## Release notes template

Build every part from the live repo files at release time, never from memory or from this skill file:

1. Opening paragraph: the first paragraph of `README.md` (the text directly under the `# Hand of Fate Access` title), verbatim.
2. `## Installation`: the body of the README's `## Installation` section, verbatim, including the Loadstone instructions and the manual install. In the manual install, reword the "Download the latest release zip" step to point at this release's asset: "Download `HandOfFateAccess-v<version>.zip` from the assets below."
3. `## Changes`: the bullet entries for this version from `CHANGELOG.md`, verbatim. Omit this entire section for the initial release (no entries).

No other sections. Do not add badges, emoji, or a generated-by footer beyond what `gh` adds on its own.

## Failure and re-run notes

- Every step before 14 leaves nothing public, so a failure there just stops; fix the cause and continue from the failed step.
- If `gh release create` fails after the tag was pushed, fix the cause and re-run step 16; the tag and both files are still valid.
- To add a missing `loadstone-release.json` to an already-published release (one cut before this skill packaged for Loadstone), use the zip that release actually carries, not a rebuild: `gh release download v<version> --pattern "HandOfFateAccess-v<version>.zip" --dir <empty folder>`, write the step 12 translations, run `./package-loadstone.sh --version <version> --zip <folder>/HandOfFateAccess-v<version>.zip`, then `gh release upload v<version> release/loadstone-release.json` and verify as in steps 17 and 18. First check that the current `loadstone-packages/hand-of-fate-access.json` still fits that zip's layout, since the manifest is frozen from the repo as it is now.
