`ScTelemetryClient` follows the telemetry service that Star Citizen serves on the player's PC (`sc.game.telemetry.v1`, gRPC on `127.0.0.1:2942`). It only reads. Reference: [API-Telemetry](https://github.com/Signal-Thread/OrbitOS/wiki/API-Telemetry).

## What the player does first

In the game, **Options > Comms, FOIP, VR & Head Tracking > Game Telemetry: Yes**. The game then creates a passphrase and saves it in the player's profile. Every client has to send it.

## Connect

```csharp
using SignalThread.Orbit.GameLog;
using SignalThread.Orbit.Telemetry;

string[] channels = [.. GameLogPaths.Candidates().Select(path => Path.GetDirectoryName(path)!).Distinct()];

var client = new ScTelemetryClient(
    port: ScUserConfig.ReadPort(channels) ?? ScTelemetryProbe.DefaultPort,
    passphrase: () => ScPassphraseLocator.Find(channels));

client.StatusChanged += status => Console.WriteLine($"{status} {client.LastError}");
client.SnapshotChanged += snapshot =>
{
    if (snapshot.Vehicle is { } ship)
        Console.WriteLine($"{ship.Name}: {ship.SpeedKmh:0} km/h, hydrogen {ship.HydrogenFuel:P0}");
};

using var stop = new CancellationTokenSource();
await client.RunAsync(stop.Token);   // reconnects until cancelled
```

The client asks for the passphrase before every attempt, so it picks up a new one by itself. To use one that the player pasted, check it with `ScTelemetryPassphrase.Parse(text, out var error)`. Never log a passphrase or put it in a crash report.

| Status | Tell the player |
|---|---|
| `Connecting` | The game isn't running, or telemetry is off |
| `Connected` | All good. Frames start after the character has spawned |
| `Unauthenticated` | The passphrase is missing or wrong |
| `NoPassphraseInGame` | Turn Game Telemetry on in the options |

`LastError` has a sentence you can show. To check once whether the service is there, without running a client, use `ScTelemetryProbe.ProbeAsync`.

## Read a snapshot

Each frame gives a new, immutable `ScTelemetrySnapshot`:

| Member | Present |
|---|---|
| `Vehicle` | In a vehicle. Null on foot |
| `Weapons`, `Turret` | When the vehicle has weapons, or the player operates a turret |
| `Actor` | After the character has spawned: vitals, location, balance, tracked contract |
| `Game` | From the first frame: menu, loading or in game, and debug figures |

Things that are easy to get wrong:

- **Null means unknown.** A vehicle without a quantum drive has a null `QuantumFuel`, not 0. For the balance use `KnownBalance`, because the game's 0 can also mean "not sent".
- **Units.** Levels are 0 to 1. `Speed` is in m/s, and `SpeedKmh` matches the game's display.
- **Stale is not disconnected.** `IsStale` is true when the stream is open but the game has sent nothing new for `StaleAfter` (5 seconds), for example while it is loading. Show the values as old.

These follow CIG's published schema. Not every unit has been checked against a running game yet.

## Events

The game also reports moments such as spawning or taking a seat. Compare counts to handle each one once:

```csharp
long seen = 0;
client.SnapshotChanged += snapshot =>
{
    if (snapshot.EventCount < seen) seen = 0;   // a new connection counts from zero
    foreach (var e in snapshot.EventsSince(seen)) Console.WriteLine($"{e.At:t} {e.Description}");
    seen = snapshot.EventCount;
};
```

## Threads

`StatusChanged`, `SnapshotChanged` and `StaleChanged` are raised on thread-pool threads, one at a time and in order. Marshal to your UI thread. Frames come quickly, so draw the latest one rather than queueing them all.

`FrameReceived` gives you the raw frame, on the thread that reads the stream. Don't block in it. `ScTelemetryState` turns recorded frames into snapshots again, which is useful in tests.
