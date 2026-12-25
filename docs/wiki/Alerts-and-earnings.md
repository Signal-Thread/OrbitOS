Two helpers that work on data you already have. They do no I/O and aren't thread-safe, so call each from one thread. `client` is the `ScTelemetryClient` from [Telemetry](Telemetry.md#connect).

## Alerts

`ScAlertMonitor` compares each telemetry snapshot with the one before and tells you when a condition **starts**, once, not on every frame. Reference: [ScAlertMonitor](https://github.com/Signal-Thread/OrbitOS/wiki/API-Telemetry#scalertmonitor).

```csharp
using SignalThread.Orbit.Telemetry;

var alerts = new ScAlertMonitor(new ScAlertThresholds { Oxygen = 0.35 });   // the others keep their defaults

client.SnapshotChanged += snapshot =>
{
    foreach (var alert in alerts.Update(snapshot))
        Console.WriteLine(alert.Critical ? $"!! {alert.Text}" : alert.Text);
};
```

- `Active` lists the conditions that hold right now, for a panel.
- An alert comes back only after its value has recovered by `Hysteresis`, so a value that hovers around the limit doesn't repeat it.
- Call `Reset()` on a new connection.

[`ScAlertKind`](https://github.com/Signal-Thread/OrbitOS/wiki/API-Telemetry#scalertkind) lists everything it watches: vitals, hull, shields, fuel, missiles, quantum travel, contract time, CrimeStat, armistice zones and more.

> An alert may show, speak or flash something. It must never trigger a [game action](Game-actions.md).

## Earnings

`ScEarningsTracker` combines the balance from telemetry with events from `Game.log`, to work out how much the player earned and from what. Reference: [ScEarningsTracker](https://github.com/Signal-Thread/OrbitOS/wiki/API-GameLog#scearningstracker).

```csharp
using SignalThread.Orbit.GameLog;

var earnings = new ScEarningsTracker();

// From the log:
void OnLogEvent(GameLogEvent e) => earnings.Apply(e);

// From telemetry:
void OnSnapshot(ScTelemetrySnapshot snapshot)
{
    if (snapshot.Actor?.KnownBalance is { } balance) earnings.ObserveBalance(balance, snapshot.ReceivedAt);
}

Console.WriteLine($"{earnings.Net:N0} aUEC, {earnings.PerHour:N0} per hour");
foreach (var (source, amount) in earnings.BySource) Console.WriteLine($"  {source}: {amount:N0}");
```

The totals come straight from the balance, but the sources are an estimate. The game doesn't say why the balance changed, so the tracker takes the latest matching event shortly before it, such as a completed contract, and otherwise uses `Other`. `PerHour` is null for the first five minutes.

Telemetry and log events arrive on different threads. Bring them onto one, or use a lock.
