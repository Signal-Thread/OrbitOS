# AGENTS.md

Operating guide for humans and AI agents working on **OrbitOS**. Read this before making changes.

## What this is

A desktop companion app for Star Citizen, driven by the game's local telemetry service and `Game.log`: no memory
reading, no injection, no packet capture. This project is unofficial and independent. It is neither endorsed nor supported by Roberts Space Industries or Cloud Imperium Games.

## Build / run / test

```sh
# The shared Nexus.* code is a submodule. Without it nothing builds.
git submodule update --init

dotnet build OrbitOS.slnx

# The desktop app on sample data (no game needed); without --sample it looks for the game.
dotnet run --project src/OrbitOS.App -- --sample

# Headless: replay Game.log and print the derived session; --watch follows the live file. See docs/STAR_CITIZEN.md.
dotnet run --project src/OrbitOS.Cli -- [--sc-log <Game.log>] [--events] [--watch]

# Community data (network, in-memory cache only; see src/StarCitizen.Community/README.md). Ship specs from the Star
# Citizen Wiki API (display or telemetry class name), and the top single-hop UEX trade runs for a hold size and budget
# (default 96 SCU, 100000 aUEC; optional UEX_API_TOKEN), then a looping route from --from <place>.
dotnet run --project src/OrbitOS.Cli -- --sc-ship DRAK_Cutlass_Black
dotnet run --project src/OrbitOS.Cli -- --sc-trade 96 100000 --from "Area18"

# Unit tests (xUnit v3 on Microsoft.Testing.Platform; global.json opts dotnet test into it, so the solution or
# project goes after --solution/--project). Filter with xUnit's own options, e.g.
# dotnet test --project tests/OrbitOS.App.Tests --filter-class "*TradeRouteCardTests"
dotnet test --solution OrbitOS.slnx

# Render the dashboard off-screen on sample data
dotnet run --project tools/OrbitOSScreenshots -- <outDir>
```

## Architecture

```
game telemetry (gRPC, 127.0.0.1:2942) ──► ScTelemetryClient ──► ScTelemetryState ──┐
                                                                                     ├──► cards, overlay, alerts, voice
Game.log ──► GameLogTailer ──► GameLogParser ──► StarCitizenSession ────────────────┘
```

| Project | Role |
|---|---|
| `src/OrbitOS.App` | Avalonia 12 desktop app (MVVM via CommunityToolkit.Mvvm), executable `OrbitOS`. Must not reference `EDNexus.*` or `SignalThread.Elite` (`tests/OrbitOS.App.Tests` enforces it). Licence list: `Assets/third-party-licenses.json` (`tools/Update-ThirdPartyLicenses.ps1`). |
| `src/OrbitOS.Core` | OrbitOS's own rules on the game data, without a UI, for the app and the CLI: alerts, earnings, labels and states of action buttons. Not published; app logic goes here and not in `SignalThread.Orbit`. |
| `src/OrbitOS.Cli` | Headless harness. References only `OrbitOS.Core`, `SignalThread.Orbit` and `StarCitizen.Community`. |
| `src/SignalThread.Orbit` | Standalone library, packed for NuGet (not on nuget.org yet): telemetry client (`Telemetry`) and Game.log reader (`GameLog`). Public API, no reference to the app. See [docs/libraries.md](docs/libraries.md); its guides are in `docs/wiki`. |
| `src/StarCitizen.Community` | Standalone clients for the Star Citizen Wiki API and UEX Corp API 2.0. Not published. |
| `external/Nexus` | Submodule: the code shared with EDNexus. OrbitOS uses `src/Nexus.Core` (settings, updates, crash-report scrubbing, Discord, voice, keybind backup), `src/Nexus.UI` (themes, card system, dialogs, shell services), `src/Shared` and `src/CrashReporting.targets`. |

**Shared code is changed in [Signal-Thread/Nexus](https://github.com/Signal-Thread/Nexus), not here.** Open a PR there, then move the pin
([CONTRIBUTING.md](CONTRIBUTING.md#shared-code-externalnexus)). Never commit a pin that is not on Nexus's `main`, and
never copy a `Nexus.*` file into this repository.

Inside the app (`tests/OrbitOS.App.Tests/ArchitectureTests.cs` enforces it):

- `Services/GameFeeds` owns a session: it alone connects to the game and follows `Game.log`, and `Stop` ends all of it. Each
  tick the dashboard takes one `FeedReading` from it, which does not change afterwards.
- `Services/OnlineLookups` is the only way to a community service. It asks for the player's permission before a request and
  before its answer is used. A card gets it together with the functions it looks things up with.
- `Settings/AppSecrets` alone reads and writes the secret store.
- `StarCitizenViewModel` puts these and the cards together. A new card is a view model and a view of its own (see
  `ScTradeRoutesViewModel`), not another part of that class. Services and settings know nothing of view models.

Product docs: [docs/ORBITOS.md](docs/ORBITOS.md) (players) and [docs/STAR_CITIZEN.md](docs/STAR_CITIZEN.md) (developers).
The site, privacy policy and terms are `docs/*.html`, published by GitHub Pages.

Code comments and docs from before the split (2026-12-25) refer to issues as `#NNN`. Those are
[Signal-Thread/EDNexus](https://github.com/Signal-Thread/EDNexus/issues) numbers. Write new ones from there as `Signal-Thread/EDNexus#NNN`.

## Conventions (do not violate without discussion)

1. **Star Citizen Developer Terms.** Telemetry and `Game.log` stay on the PC unless the player turned on that specific
   transfer. Never pool data, track or profile. Game actions are sent only by a button press, never by telemetry, an alert or a
   timer. No CIG or RSI logos, artwork or marks; "for Star Citizen" in plain text only. The disclaimer goes on every
   release, listing and page. A new transfer changes the privacy policy, `docs/STAR_CITIZEN.md`, `docs/ORBITOS.md` and the
   installer's summary in the same PR.
2. **One writer.** Only the session and telemetry state classes change their state. Cards and the overlay read it.
3. **Parse defensively.** Telemetry fields and log lines change between patches. A missing field or an unknown line
   must not throw.
4. **Cross-platform.** Anything OS-specific (overlay, voice) goes behind an interface with a no-op fallback.
5. **Match surrounding style**: nullable enabled, file-scoped namespaces, XML docs on public types.
6. **Sample data.** Every card works without the game through `ScSampleFeed` (Settings → Developer options, or `--sample`).
   A new card gets sample data too.
7. **No hardcoded colors.** Use the palette in `Nexus.UI` (`Themes/Palettes/Blue.axaml`) through `{StaticResource ...}`. Put a card in
   `<controls:CardFrame Classes="card">`, never a `Border`. Headers and readouts use `{StaticResource HudFont}`.
8. **No silent failures.** A `catch` that carries on calls `Failures.Report("Area: step", ex)` (`Nexus.Core.Telemetry`), which
   logs it and sends it to Sentry only when it is a *fault* and the user has opted in. `FailureClassifier` decides which:
   - *environmental* (no network, a service down, a locked file): the local log. Retry or do without.
   - *the user can fix it* (a refused key or sign-in, a full disk): call `Failures.Prompt` with what to do, and
     `UserPrompts.Clear` once it works again. Never sent to Sentry.
   - *fault* (a bug, data in a shape we don't understand): log, send, and recover as well as possible.

   Keep the area text constant (it groups reports) and free of user data. It is sent, but the exception's message is not
   (Star Citizen Developer Terms), so nothing from the telemetry may go in it. The same goes for the usage statistics (`UsageMetrics`): count what the player does in
   OrbitOS, never what the game reports. Not failures, so not reported: cancellation the
   app asked for, and input a person is still typing. Start background work with `.Forget(...)`, never `_ =`. The
   `SignalThread.*` and `StarCitizen.Community` libraries can't reference `Nexus.Core`: they call `LibraryFaults`
   (`external/Nexus/src/Shared`), which `LibraryFaultListener` picks up.

## Definition of done

- Builds clean with no new warnings, tests green.
- Tried on sample data, or on real telemetry or a real `Game.log` where it matters.
- Honours the conventions above.
- The PR description says what was verified and how.
