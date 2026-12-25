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
| `add-release.sh` | Adds a version to the metainfo release list (see [Release list](#release-list)) |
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
   Requires a submission (see below) and consumes the payload tarball.

Both artifacts are produced by `build-flatpak.sh` and attached to each GitHub Release by
`.github/workflows/release.yml`.

## Why a pre-built payload (not build-from-source)

Flathub's builders block network access during the build, so `dotnet restore` can't run there.
Since OrbitOS already publishes a **self-contained** bundle (its own .NET runtime, no ICU via
`InvariantGlobalization`), the manifest consumes that bundle as a checksummed `archive` source.
The Windows installer is likewise built from a self-contained publish, so each platform ships
one pre-built artifact.

## Local build & test

```sh
# 1. Publish the payload (creates ./publish/OrbitOS and ./out/OrbitOS-*.tar.gz, prints the sha256).
./build-flatpak.sh 0.1.0

# 2. For a fast local loop, swap the manifest's `archive` source for the publish dir:
#      - type: dir
#        path: publish/OrbitOS
#        dest: app-payload
#    (leave the other file: sources as-is), then:
flatpak install -y flathub org.freedesktop.Platform//26.08 org.freedesktop.Sdk//26.08
flatpak-builder --user --install --force-clean build-dir \
  io.github.Signal_Thread.OrbitOS.yml
flatpak run io.github.Signal_Thread.OrbitOS
```

`.github/workflows/flatpak.yml` builds, installs and starts the bundle when this folder changes, so a runtime bump is tried
before a release.

## Release list

The metainfo lists the shipped versions, newest first, with a short note for users. Before tagging:

1. Run `./add-release.sh <version> <date>`, write a `<description>` for the new entry, and commit it.
2. If that was not done, `release.yml` runs the same script on its own checkout, so the bundle still lists its version
   (with a link to the GitHub release, no notes). That edit is not committed: add the entry to `main` afterwards.

Once the release is published, point the manifest's `archive` source at its tarball: set `url` and `sha256`
(from the `.tar.gz.sha256` asset). The hash cannot be known before the release is built.

A runtime is supported for about two years. After that, software stores warn that the app no longer gets updates, so move the
manifest to a newer one before then.

## Flathub

OrbitOS is not on Flathub. A submission needs at least one hosted screenshot in the metainfo, and Flathub's
[requirements](https://docs.flathub.org/docs/for-app-authors/requirements) (as of December 2026) want a manifest without
AI-generated content, disclosure of AI use in the app, and a build from source. The Flathub notes in
[EDNexus's Flatpak README](https://github.com/Signal-Thread/EDNexus/blob/main/packaging/flatpak/README.md#submitting-to-flathub)
apply here too.

## Sandbox permissions

The manifest says what each permission is for. There is no access to the game's folder: Game.log detection only knows Windows
paths, so on Linux the player picks the file in the file chooser. App settings are written under `~/.var/app/<app-id>`.

Don't switch `x11` to `wayland` + `fallback-x11`: that withholds X11 on every Wayland session and the app dies at startup
with `XOpenDisplay failed`.
