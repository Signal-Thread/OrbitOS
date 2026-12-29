# Contributing to OrbitOS

## Getting started

```sh
git clone --recurse-submodules https://github.com/Signal-Thread/OrbitOS
dotnet build OrbitOS.slnx
dotnet test --solution OrbitOS.slnx                  # unit tests (xUnit): keep them green
dotnet run --project src/OrbitOS.App -- --sample     # the desktop app on sample data
dotnet run --project src/OrbitOS.Cli                 # headless harness, see docs/STAR_CITIZEN.md
```

Requires the **.NET 10 SDK**. `error MSB9008` or "project not found" under `external/Nexus` means the submodule is
missing: `git submodule update --init`.

## Shared code: `external/Nexus`

`Nexus.Core` and `Nexus.UI` (settings, updates, crash reporting, the card system, themes, dialogs) are shared with
EDNexus and live in [Signal-Thread/Nexus](https://github.com/Signal-Thread/Nexus). This repository has it as a submodule pinned to one commit
([ADR 0002](docs/adr/0002-orbitos-in-its-own-repository.md)). To change shared code:

1. Edit it in `external/Nexus`, try it here, and open a PR in Signal-Thread/Nexus.
2. Once it is merged, move the pin here and commit it with whatever OrbitOS needs for it:

   ```sh
   git submodule update --remote external/Nexus     # Nexus's main
   git add external/Nexus
   ```

Dependabot also proposes the newest pin every week. After a pull that moved the pin, run `git submodule update`
(or set `git config submodule.recurse true` once).

## Workflow

1. Pick or open an issue.
2. Branch from `main`.
3. Make the change, following the conventions in [`AGENTS.md`](AGENTS.md).
4. Run the tests. Warnings are build errors (see `Directory.Build.props`), so the build must be warning-free.
5. Open a PR (the template is applied automatically) and reference `Closes #<issue>`.

Never commit `Game.log` files, telemetry passphrases, secrets or build output.

## Releasing

Push a tag `v<version>` on a commit on `main`. `.github/workflows/release.yml` tests it, builds the Windows installer and
the Flatpak bundle, and publishes the GitHub release. Nothing has to be updated before
or after it. Notes for software stores are optional and go in before tagging
([packaging/flatpak/README.md](packaging/flatpak/README.md#release-list)).

Copies of OrbitOS 1.4 and older look for updates in EDNexus's latest release only. EDNexus's release workflow attaches the
newest OrbitOS installer from here, so they get it with the next EDNexus release.

Actions secrets: `SENTRY_DSN` (crash reports are off in a build without it) and, optionally, `SENTRY_AUTH_TOKEN`
(uploads debug symbols for readable stack traces) and `WINGET_TOKEN` ([packaging/winget](packaging/winget/README.md)).
