# OrbitOS Flatpak

Flatpak is the packaging target for **SteamOS / Steam Deck** — the Deck's root filesystem is
immutable, so `.deb`/`pacman` installs don't stick, and Flathub is preconfigured in Desktop
Mode's Discover store. The same build also runs on Ubuntu, Debian, Fedora, Arch, etc.

## Files

| File | Purpose |
|------|---------|
| `io.github.Signal_Thread.OrbitOS.yml` | The Flatpak manifest |
| `io.github.Signal_Thread.OrbitOS.metainfo.xml` | AppStream metadata (**required** by Flathub) |
| `io.github.Signal_Thread.OrbitOS.desktop` | Desktop entry |
| `orbitos` | In-sandbox launcher (`/app/bin/orbitos` → the .NET apphost) |
| `add-release.sh` | Completes the metainfo release list (see [Release list](#release-list)) |
| `build-flatpak.sh` | Publishes the payload tarball **and** standalone `.flatpak` bundle |

The app ID is `io.github.Signal_Thread.OrbitOS` (hyphens aren't allowed in Flatpak IDs,
so the `Signal-Thread` org becomes `Signal_Thread`). If you'd rather verify the
`signal-and-thread.com` domain on Flathub, rename everything to `com.signal_and_thread.OrbitOS`.

## Two ways to ship

1. **Standalone `.flatpak` bundle** — a single file users download from the GitHub Release and
   sideload. No Flathub account or review needed; good for immediate distribution.
   ```sh
   flatpak install --user ./OrbitOS-<version>.flatpak
   flatpak run io.github.Signal_Thread.OrbitOS
   ```
   The bundle carries the app, not the runtime; `flatpak` pulls `org.freedesktop.Platform`
   from Flathub on install (Steam Deck has Flathub preconfigured). Trade-off vs. Flathub:
   **no automatic updates** — the user reinstalls to upgrade.

2. **Flathub** — listed in software centres (incl. the Deck's Discover) with automatic updates.
   Requires a submission (see below).

Both artifacts are produced by `build-flatpak.sh` and attached to each GitHub Release by
`.github/workflows/release.yml`.

## Why a pre-built payload (not build-from-source)

Flathub's builders block network access during the build, so `dotnet restore` can't run there.
Since OrbitOS already publishes a **self-contained** bundle (its own .NET runtime, no ICU via
`InvariantGlobalization`), the manifest packs the output of that publish (`publish/OrbitOS`), which `build-flatpak.sh` makes first.
The Windows installer is likewise built from a self-contained publish, so each platform ships
one pre-built artifact.

## Local build & test

```sh
# 1. Publish the payload (creates ./publish/OrbitOS and ./out/OrbitOS-*.tar.gz, prints the sha256).
./build-flatpak.sh 0.1.0

# 2. Build and install from it:
flatpak install -y flathub org.freedesktop.Platform//26.08 org.freedesktop.Sdk//26.08
flatpak-builder --user --install --force-clean build-dir \
  io.github.Signal_Thread.OrbitOS.yml
flatpak run io.github.Signal_Thread.OrbitOS
```

`.github/workflows/flatpak.yml` builds, installs and starts the bundle when this folder changes, so a runtime bump is tried
before a release.

## Release list

The metainfo lists the shipped versions, newest first. `release.yml` runs `add-release.sh`, which adds the version being
released and any earlier one that is missing, from the git tags. The result goes into the bundle and is not committed, so
**nothing has to be updated after a release**.

Such an entry has a link to the GitHub release but no notes. For notes in software stores, run
`./add-release.sh <version> <date>` before tagging, write a `<description>` for the new entry, and commit it. This is optional.

A runtime is supported for about two years. After that, software stores warn that the app no longer gets updates, so move the
manifest to a newer one before then.

## Flathub

OrbitOS is not on Flathub. A submission needs at least one hosted screenshot in the metainfo, and Flathub's
[requirements](https://docs.flathub.org/docs/for-app-authors/requirements) (as of December 2026) want a manifest without
AI-generated content, disclosure of AI use in the app, and a build from source. The Flathub notes in
[EDNexus's Flatpak README](https://github.com/Signal-Thread/EDNexus/blob/main/packaging/flatpak/README.md#submitting-to-flathub)
apply here too.

## Sandbox permissions

The manifest says what each permission is for. App settings are written under `~/.var/app/<app-id>`.

**The game's folder.** The app can read, but not change, the game's folder in the two places where the Star Citizen Linux
Users Group's installers put it: the LUG Helper's `~/Games/star-citizen` prefix and the RSI Launcher Flatpak's. It finds
Game.log there by itself. It sees nothing else of the home folder, so for any other place (Lutris, Heroic, Bottles, Steam, an SD card) either

- choose the game's folder in Settings → Star Citizen → Game folder. The file chooser then gives the app access to that folder only. Choose the
  folder (`LIVE` or `StarCitizen`), not Game.log itself: the game replaces that file at each start, and the telemetry
  passphrase is in another one; or
- give it access by hand, then restart OrbitOS and choose the folder in Settings:
  `flatpak override --user --filesystem="/path/to/StarCitizen:ro" io.github.Signal_Thread.OrbitOS`

Don't switch `x11` to `wayland` + `fallback-x11`: that withholds X11 on every Wayland session and the app dies at startup
with `XOpenDisplay failed`.
