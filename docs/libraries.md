# SignalThread.Orbit

The Star Citizen readers in OrbitOS are a library with no app dependency that other .NET developers can use. It is in
`src/SignalThread.Orbit` and packed for NuGet, but not on nuget.org yet:

| Namespace | What it is |
|---|---|
| `SignalThread.Orbit.Telemetry` | Client for the game's local `sc.game.telemetry.v1` gRPC service |
| `SignalThread.Orbit.GameLog` | `Game.log` reader and session state |

Licence: `MIT AND LicenseRef-StarCitizen-Developer-Terms`. **SignalThread.Orbit is unofficial and independent. It is
neither endorsed nor supported by Roberts Space Industries or Cloud Imperium Games.** The name uses our own brand, never
"Star Citizen" or "RSI" (Developer Terms s.3). How to use it, from source for now, is on the
[wiki](https://github.com/Signal-Thread/OrbitOS/wiki/Getting-started), and the [package's README](../src/SignalThread.Orbit/README.md)
has a short version.

`src/StarCitizen.Community` (Wiki and UEX clients) is not published: the Star Citizen Wiki API's terms don't
allow commercial use, which doesn't fit an openly licensed package.

The Elite Dangerous counterpart, `SignalThread.Elite`, is in
[Signal-Thread/EDNexus](https://github.com/Signal-Thread/EDNexus/blob/main/docs/libraries.md).

## What's in SignalThread.Orbit, licence-wise

- **Our code** (everything outside the namespace `Sc.Game.Telemetry.V1`): MIT.
- **RSI material**: the official schemas `api.proto` and `types.proto` (unmodified, from the Star Citizen
  SDK, see `src/SignalThread.Orbit/Protos/README.md`) and the C# that Grpc.Tools generates from them,
  compiled into the same assembly as `Sc.Game.Telemetry.V1`. Licensed by Roberts Space Industries under
  the Star Citizen Developer Terms and Licence.

nuget.org can't show a `LicenseRef-` expression, so the package's licence is the file `LICENSE.txt`,
built from `src/SignalThread.Orbit/PACKAGE-LICENSE.txt`: our MIT text, then the full Developer Terms.
The package also carries the unmodified `.proto` files and the terms text under `licenses/`. `dotnet pack`
fails if `PACKAGE-LICENSE.txt` stops containing the current terms file verbatim, so a schema/terms update
can't ship a stale licence.

The `GameLog` part contains no RSI material (it only recognises text patterns in a log file the game
writes on the player's PC), so its code is plain MIT. It ships in the same assembly as the schemas though, so
the package as a whole carries both licences.

## Your obligations if you build on SignalThread.Orbit

Anyone who uses the package receives the schema part directly from RSI under the Developer
Terms, and the terms also apply to anyone who builds, distributes or operates a tool that connects to the
game. This is a plain-language summary for orientation, not legal advice; the full text in the package's
`LICENSE.txt` is what applies.

- **Free only.** Keep the tool, its documentation and every feature free: no fees, advertising,
  sponsorship, paywalls, paid bundles or tied purchases. Voluntary donations are allowed with conditions
  (name the recipient, say RSI neither collects nor endorses them, give donors no benefits). Commercial
  use needs RSI's written agreement. (s.2)
- **Star Citizen only.** Use the materials and adaptations only for Star Citizen, not Squadron 42 or
  another title, and not in a general-purpose product, without RSI's written permission. (s.1)
- **Your own brand.** Use your own name, describe compatibility in plain text, and state on public
  releases that your project is independent and not endorsed or supported by RSI or Cloud Imperium Games.
  No game artwork or logos (and keep StarDeck icons out of repositories and builds). (s.3)
- **Player-initiated actions only.** Send only documented commands that the player deliberately
  initiates (a button press or an accessible input). A display may update automatically from telemetry,
  but a telemetry update, timer or loop must never trigger a game action. No automation, bots or macros.
  `ScGameActions` is the only part that sends anything; call it from user input only. (s.4)
- **Keep telemetry on the device.** Process only what the player needs for the feature they chose. Keep
  telemetry on the player's PC and connected local peripherals unless the SDK documentation permits a
  specific transfer and the player turns it on. Don't sell, pool across players, track, profile or
  re-identify, or use it for advertising. (s.5)
- **Tell players first.** Before installation, explain what the tool does, its limits and how it uses
  data, and give a support and privacy contact. Keep the passphrase out of logs, crash reports and public
  code. (s.4, s.5)
- **Ship the licence.** Include the Developer Terms and required notices with every copy you distribute
  (the package's `LICENSE.txt` does this for the package itself; include it in your app's third-party
  notices). Mark any changes you make to RSI materials. (s.1)

Only the schemas and generated code carry these terms, and our own code is MIT. The two ship in one assembly
though, so in practice the rules above apply to every application that uses SignalThread.Orbit.

## Documentation

The guides and the API reference are on the [wiki](https://github.com/Signal-Thread/OrbitOS/wiki). Don't edit them there: the guides are the
files in [`docs/wiki`](wiki), and the reference is written from the doc comments. `.github/workflows/wiki.yml` builds and
link-checks the pages on a pull request, and publishes them when the change reaches `main`. A public member without a doc
comment fails the build. To build the pages locally into `artifacts/wiki`:

```sh
dotnet publish src/SignalThread.Orbit -c Release -o artifacts/lib
dotnet run tools/BuildWiki.cs -- artifacts/lib/SignalThread.Orbit.dll docs/wiki artifacts/wiki https://github.com/Signal-Thread/OrbitOS/wiki
```

The wiki has to exist before the workflow can publish to it: turn on **Settings → General → Features → Wikis**, then save a
first page on the wiki tab. The workflow replaces it.

## Errors

The library doesn't log. A client returns a result that says what went wrong, and a failure it recovers from by itself is
also written to a [`DiagnosticListener`](https://learn.microsoft.com/dotnet/api/system.diagnostics.diagnosticlistener)
named `SignalThread`, as the event `SignalThread.Fault` with a `KeyValuePair<string, Exception>`: where it happened and
what was thrown. Nothing is written unless an application subscribes. The telemetry passphrase is never in
it. `external/Nexus/src/Nexus.Core/Telemetry/LibraryFaultListener.cs` is a complete subscriber.

## Releasing

`.github/workflows/libraries.yml` runs on a tag. The library has its own version, apart from the app's:

```sh
git tag orbit-lib-v0.1.0-preview.1 && git push origin orbit-lib-v0.1.0-preview.1
```

The tag must point at a commit on `main`. The workflow runs that library's tests, packs it with the version from
the tag and uploads the `.nupkg`/`.snupkg` as a workflow artifact. The publish job then waits for approval and
pushes them to nuget.org. A manual run packs only and never publishes. A published id or version can be unlisted
but not deleted or renamed.

### Trying a build before it goes to nuget.org

Every OrbitOS release (tags `v*`) from the one after v1.9.0 also has the library attached, packed from the same commit by `release.yml`:
`SignalThread.Orbit.<next version>-orbitos.<OrbitOS version>.nupkg` and its `.snupkg`. It is never pushed to nuget.org.
[Getting started](wiki/Getting-started.md) says how to install it. `<next version>` is `VersionPrefix` in
`src/SignalThread.Packaging.props`: raise it after each library release.

### One-time setup

Publishing uses nuget.org [Trusted Publishing](https://learn.microsoft.com/nuget/nuget-org/trusted-publishing), so
there is no API key to store or renew.

1. On GitHub, **Settings → Environments → New environment**, named `nuget`:
   - **Required reviewers**: the maintainer. Leave **Prevent self-review** off if they also push the tags.
   - **Deployment branches and tags**: selected, with the tag rule `orbit-lib-v*`.
   - **Environment variables**: `NUGET_USER`, the nuget.org profile name (not the email address).
2. On nuget.org, **username → Trusted Publishing**, add a policy:
   - Repository owner `Signal-Thread`, repository `OrbitOS`, workflow file `libraries.yml`, environment `nuget`.
   - Scope: push new packages and package versions, glob pattern `SignalThread.Orbit*`.
   - Policy owner: the nuget.org organization, so that the package shows it as its owner. `NUGET_USER` stays the
     profile name of the member who made the policy.

Until `NUGET_USER` exists on the environment, the publish job fails instead of publishing without approval.

## Follow-ups

- `SignalThread.Orbit.Testing`: the in-process fake game server and frame fixtures (Signal-Thread/EDNexus#385) as a separate
  package, so other developers can test without the game.
- Public API tracking (`Microsoft.CodeAnalysis.PublicApiAnalyzers`, `PublicAPI.Shipped.txt`) before 1.0.
- `net8.0` target if it turns out to be cheap.
