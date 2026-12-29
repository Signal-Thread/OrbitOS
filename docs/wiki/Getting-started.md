SignalThread.Orbit targets **.NET 10**. The API is experimental and will change before 1.0. Read the [rules for your application](Rules-for-your-application.md) before you build on it.

## Add it to your project

The package is not on nuget.org yet. Until it is, use the test build attached to an OrbitOS release, or build it from source.

### From an OrbitOS release

[OrbitOS releases](https://github.com/Signal-Thread/OrbitOS/releases) after v1.9.0 have a `SignalThread.Orbit.<version>.nupkg` attached. Download it into a folder and use that folder as a package source, next to nuget.org for the gRPC packages it needs:

```sh
dotnet nuget add source "$PWD/packages" --name orbit-local
dotnet add MyTool.csproj package SignalThread.Orbit --version 0.1.0-orbitos.1.10.0   # the version in the file name
```

### From source

The repository has a submodule that the library needs:

```sh
git clone --recurse-submodules https://github.com/Signal-Thread/OrbitOS.git
```

Then either reference the project:

```sh
dotnet add MyTool.csproj reference OrbitOS/src/SignalThread.Orbit/SignalThread.Orbit.csproj
```

or pack it into a folder and use that folder as a package source in the same way:

```sh
dotnet pack OrbitOS/src/SignalThread.Orbit -c Release -o ./packages
dotnet nuget add source "$PWD/packages" --name orbit-local
dotnet add MyTool.csproj package SignalThread.Orbit --version 0.1.0-dev
```

A local pack is always `0.1.0-dev`. Pass `-p:Version=...` to give it another version, because NuGet caches a version it has already seen.

## Which part do you need?

| | [Telemetry](Telemetry.md) | [Game.log](Game-log.md) |
|---|---|---|
| Source | The game's official local service | A debug log the game writes |
| Player has to turn it on | Yes, in the game's options | No |
| Good for | Ship state, vitals, balance, location, tracked contract | Contract history, purchases, party, crimes, shard |
| Can break with a patch | Rarely: CIG publishes the schema | Often: lines change or disappear without notice |

Many tools use both. Neither touches the game's process: no memory reading and no injection.

## Find the game

`GameLogPaths` knows where the game is usually installed, and reads the RSI Launcher's log for other places. The telemetry client needs the same folders, one per channel (LIVE, PTU and so on), to find the passphrase:

```csharp
using SignalThread.Orbit.GameLog;

string? log = GameLogPaths.Resolve();   // the newest Game.log, or null
string[] channels = [.. GameLogPaths.Candidates().Select(path => Path.GetDirectoryName(path)!).Distinct()];
```

Automatic detection works on Windows, and on Linux for the Wine and Proton prefixes of the usual launchers. For an unusual install, ask the player for the folder and pass it to `GameLogPaths.Resolve(folder)`, or set `STARCITIZEN_GAMELOG` to the log or the folder it is in.

## When something fails

The library doesn't log, and problems with the game don't throw. Look at `ScTelemetryClient.Status` and `LastError`, `ScActionResult.Outcome`, or `GameLogTailer.OpenError`. Failures that the library handles are also written to a [`DiagnosticListener`](https://learn.microsoft.com/dotnet/api/system.diagnostics.diagnosticlistener) named `SignalThread`, as the event `SignalThread.Fault`. The passphrase is never in it. [This class](https://github.com/Signal-Thread/EDNexus/wiki/Results-and-errors#log-failures) sends those events to your log.
