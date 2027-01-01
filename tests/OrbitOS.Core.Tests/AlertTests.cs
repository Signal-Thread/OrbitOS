using Google.Protobuf;
using Sc.Game.Telemetry.V1;

namespace OrbitOS.Core.Tests;

public class AlertTests
{
    private static readonly DateTimeOffset T = new(2026, 12, 15, 6, 0, 0, TimeSpan.Zero);

    private static ScActor Actor(float health = 100, float oxygen = 100, float hunger = 100, float thirst = 100,
        float bodyTemp = 36.5f, string loco = "On foot", bool breathable = true)
        => new(new ScGauge(health, 100), new ScGauge(oxygen, 100), new ScGauge(hunger, 100), new ScGauge(thirst, 100),
            new ScGauge(bodyTemp, 100), 60, 1, loco, "", "", 1_000, 20, breathable);

    private static ScVehicle Ship(float hull = 1, float? shields = 1, float h2 = 1, float qt = 1)
        => new("Cutlass", "DRAK_Cutlass_Black", "Drake", "Spaceship", hull, shields, 0, h2, qt, 0, false, null, "SCM", false, true, false);

    private static ScTelemetrySnapshot Snap(ScActor? a = null, ScVehicle? v = null, ScTelemetryEvent[]? events = null, long eventCount = 0)
        => new(v, a, events ?? [], 1, T) { EventCount = eventCount };

    [Fact]
    public void Raises_once_on_the_edge_and_clears_with_hysteresis()
    {
        var m = new ScAlertMonitor();
        Assert.Empty(m.Update(Snap(Actor(oxygen: 50))));
        var raised = m.Update(Snap(Actor(oxygen: 20)));
        Assert.Equal(ScAlertKind.OxygenLow, Assert.Single(raised).Kind);
        Assert.Empty(m.Update(Snap(Actor(oxygen: 10))));            // still low: not again
        Assert.Empty(m.Update(Snap(Actor(oxygen: 27))));            // above the level but inside the hysteresis
        Assert.Single(m.Active);
        m.Update(Snap(Actor(oxygen: 40)));                           // recovered
        Assert.Empty(m.Active);
        Assert.Single(m.Update(Snap(Actor(oxygen: 5))));            // re-armed
    }

    [Fact]
    public void Vitals_hunger_thirst_and_temperature()
    {
        var m = new ScAlertMonitor();
        var kinds = m.Update(Snap(Actor(health: 20, hunger: 10, thirst: 10, bodyTemp: 39.5f))).Select(a => a.Kind).ToHashSet();
        Assert.Equal(new HashSet<ScAlertKind> { ScAlertKind.HealthLow, ScAlertKind.Hungry, ScAlertKind.Thirsty, ScAlertKind.BodyTooHot }, kinds);
        Assert.Equal(ScAlertKind.BodyTooCold, Assert.Single(m.Update(Snap(Actor(health: 20, hunger: 10, thirst: 10, bodyTemp: 33f)))).Kind);
    }

    [Fact]
    public void Unbreathable_air_only_after_the_stream_said_breathable_and_not_when_seated()
    {
        var m = new ScAlertMonitor();
        Assert.Empty(m.Update(Snap(Actor(breathable: false))));      // never seen "breathable": could just be missing
        m.Update(Snap(Actor(breathable: true)));
        Assert.Empty(m.Update(Snap(Actor(breathable: false, loco: "Seated"))));
        Assert.Equal(ScAlertKind.AirNotBreathable, Assert.Single(m.Update(Snap(Actor(breathable: false, loco: "EVA")))).Kind);
    }

    [Fact]
    public void Ship_levels_and_shield_collapse()
    {
        var m = new ScAlertMonitor();
        Assert.Empty(m.Update(Snap(v: Ship())));
        var kinds = m.Update(Snap(v: Ship(hull: 0.2f, shields: 0, h2: 0.1f, qt: 0.1f))).Select(a => a.Kind).ToHashSet();
        Assert.Equal(new HashSet<ScAlertKind> { ScAlertKind.HullLow, ScAlertKind.ShieldsDown, ScAlertKind.HydrogenLow, ScAlertKind.QuantumFuelLow }, kinds);
        m.Update(Snap());                                            // left the ship
        Assert.Empty(m.Active);
    }

    [Fact]
    public void Shields_at_zero_from_the_start_are_not_a_collapse()
    {
        var m = new ScAlertMonitor();
        Assert.Empty(m.Update(Snap(v: Ship(shields: 0))));
    }

    [Fact]
    public void Jump_reserve_warns_once_per_destination()
    {
        var m = new ScAlertMonitor();
        var ship = Ship(qt: 0.3f);
        Assert.Empty(m.Update(Snap(v: ship)));
        Assert.Equal(ScAlertKind.QuantumFuelLowForJump, Assert.Single(m.Update(Snap(v: ship), "ARC_L1")).Kind);
        Assert.Empty(m.Update(Snap(v: ship), "ARC_L1"));
        Assert.Single(m.Update(Snap(v: ship), "Baijini"));
        m.Update(Snap(v: ship));                                     // arrived: no pending target
        Assert.DoesNotContain(m.Active, a => a.Kind == ScAlertKind.QuantumFuelLowForJump);
        Assert.Empty(m.Update(Snap(v: Ship(qt: 0.9f)), "Baijini"));  // enough fuel
    }

    [Fact]
    public void Downed_is_raised_per_new_event_and_cleared_by_respawn()
    {
        var m = new ScAlertMonitor();
        m.Update(Snap(Actor()));                                     // the first snapshot only sets the baseline
        var downed = new ScTelemetryEvent(T, ScTelemetryEventKind.Downed);
        Assert.Contains(m.Update(Snap(Actor(health: 10), events: [downed], eventCount: 1)), a => a.Kind == ScAlertKind.Downed);
        Assert.DoesNotContain(m.Update(Snap(Actor(health: 10), events: [downed], eventCount: 1)), a => a.Kind == ScAlertKind.Downed);
        m.Update(Snap(Actor(health: 10), events: [downed, new ScTelemetryEvent(T, ScTelemetryEventKind.Respawned)], eventCount: 2));
        Assert.DoesNotContain(m.Active, a => a.Kind == ScAlertKind.Downed);
    }

    [Fact]
    public void Events_already_in_the_first_snapshot_are_not_replayed()
    {
        var m = new ScAlertMonitor();
        Assert.Empty(m.Update(Snap(Actor(), events: [new ScTelemetryEvent(T, ScTelemetryEventKind.Downed)], eventCount: 1)));
    }

    [Fact]
    public void Missile_warning_is_raised_once_per_lock()
    {
        var m = new ScAlertMonitor();
        ScTelemetrySnapshot Snap(ScWarning? w) => new(
            new ScVehicle("Ship", "X", "M", "Spaceship", 1, 1, 0, 1, 1, 0, false, null, null, null, true, false)
            { Warnings = w is { } x ? new Dictionary<string, ScWarning> { ["MISL"] = x } : new Dictionary<string, ScWarning>() },
            null, [], 1, DateTimeOffset.Now);
        Assert.Empty(m.Update(Snap(ScWarning.Minor)));
        Assert.Equal(ScAlertKind.MissileWarning, Assert.Single(m.Update(Snap(ScWarning.MajorFlashing))).Kind);
        Assert.Empty(m.Update(Snap(ScWarning.Major)));
        Assert.Empty(m.Update(Snap(null)));
        Assert.Single(m.Update(Snap(ScWarning.Major)));
    }

    [Fact]
    public void Combat_alerts_fire_from_the_fixture()
    {
        var state = new ScTelemetryState();
        var alerts = new ScAlertMonitor();
        var raised = File.ReadLines(Path.Combine(AppContext.BaseDirectory, "Fixtures", "combat.jsonl"))
            .Where(l => l.Length > 0)
            .SelectMany((l, i) => alerts.Update(state.Apply(JsonParser.Default.Parse<TelemetryStreamResponse>(l), T.AddMilliseconds(50 * i))))
            .Select(a => a.Kind).ToList();
        Assert.Contains(ScAlertKind.MissileWarning, raised);
        Assert.Contains(ScAlertKind.ShieldsDown, raised);
    }

    [Fact]
    public void Alerts_hold_while_loading()
    {
        var alerts = new ScAlertMonitor();
        var low = new ScActor(new ScGauge(5, 100), null, null, null, null, 0, 0, "", "", "", 0, 0, false);
        var loading = new ScTelemetrySnapshot(null, low, [], 1, DateTimeOffset.Now) { Game = new ScGameInfo(ScGameState.Loading, false, null) };
        Assert.Empty(alerts.Update(loading));
        Assert.Contains(alerts.Update(loading with { Game = new ScGameInfo(ScGameState.InGame, false, null) }), a => a.Kind == ScAlertKind.HealthLow);
    }
}
