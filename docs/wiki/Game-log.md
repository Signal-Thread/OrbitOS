`SignalThread.Orbit.GameLog` turns the lines of `Game.log` into typed events, and events into the state of the session. Reference: [API-GameLog](https://github.com/Signal-Thread/OrbitOS/wiki/API-GameLog).

`Game.log` is a debug log, not an API. Lines change or vanish between patches, so an event you rely on can stop coming. Unknown lines are skipped and never throw. Login, shard, location, jurisdiction, armistice and party lines were checked against a real log. The formats for contracts, crimes, injuries, quantum travel and shops come from other public parsers and still have to be confirmed on 5.0. For live ship and character data use [telemetry](Telemetry.md).

## Follow the log

```csharp
using SignalThread.Orbit.GameLog;

var path = GameLogPaths.Resolve() ?? throw new InvalidOperationException("Game.log not found");
var session = new StarCitizenSession();
session.Changed += e =>
{
    switch (e)
    {
        case ContractUpdated { Change: ContractChange.Completed } contract:
            Console.WriteLine($"Completed: {contract.Title}");
            break;
        case LocationChanged moved:
            Console.WriteLine($"Now at {ScNames.Location(moved.Location)}");
            break;
        case FundsReceived funds:
            Console.WriteLine($"{funds.From} sent {funds.Amount:N0} aUEC");
            break;
    }
};

var tailer = new GameLogTailer(path);
using var stop = new CancellationTokenSource();
await tailer.RunAsync(session.Apply, TimeSpan.FromSeconds(1), stop.Token);
```

- The first poll reads the whole file, so you get the session so far before the live events. Compare `e.Timestamp` with the current time before you announce anything.
- The game starts a new log on every launch. The tailer notices and starts over, and the `LogStarted` event resets the session.
- The file is opened briefly for each poll, with full sharing, so the game keeps writing undisturbed.

`RunAsync` calls you from its own polling. To poll on your own timer, call `Poll()`: it returns the new events, `SessionRestarted` says whether a new log began, and `OpenError` says why the file couldn't be opened.

- A poll can end anywhere, even inside a character. An unfinished line waits for the next poll. A line over 1 MiB is skipped.
- The file is read in small chunks, so a large log takes memory for its events, not its text. `Poll()` still returns all new events in one list.
- If reading fails after the file was opened, `Poll()` returns the events completed so far, or throws when there are none. The next poll continues where it stopped, without lost or repeated events. `RunAsync` ends with that exception; call it again to continue.

## The session

`StarCitizenSession` holds what the log has said so far: handle, version, channel, shard, location, ship, active contracts, purchases, crimes, injuries, party and more. A value stays null or empty until the log mentions it. Only `Apply` changes it, and it isn't thread-safe, so read it on the thread that applies events.

All the events derive from `GameLogEvent`. HUD messages without a type of their own arrive as `HudNotification` with their text. The [API reference](https://github.com/Signal-Thread/OrbitOS/wiki/API-GameLog) lists them all.

## Names

The log uses internal codes. `ScNames` makes them readable: `DRAK_Cutlass_Black` becomes "Drake Cutlass Black". It works by rules, not from a list of names, so an unknown code comes back tidied up rather than translated.

## Old logs

```csharp
var old = new StarCitizenSession();
foreach (var e in GameLogTailer.ReadAll(backupPath)) old.Apply(e);
Console.WriteLine($"{old.ContractsCompleted} contracts, {old.QuantumJumps} quantum jumps");
```

The game keeps earlier logs in the `logbackups` folder next to `Game.log`. If you have the lines from somewhere else, give them to `GameLogParser.Feed` in order and call `Flush` at the end.

A log contains the player's handle and other players' names. Keep it on the player's PC, and don't commit real logs as test data.
