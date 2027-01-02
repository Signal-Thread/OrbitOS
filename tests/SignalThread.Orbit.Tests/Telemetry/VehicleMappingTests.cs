using Sc.Game.Telemetry.V1;

namespace SignalThread.Orbit.Telemetry.Tests;

public class VehicleMappingTests
{
    [Fact]
    public void Heading_power_groups_and_levels_are_mapped()
    {
        var s = new ScTelemetryState();
        s.Apply(new TelemetryStreamResponse
        {
            Vehicle = new VehicleFrame
            {
                State = new VehicleState
                {
                    ClassName = "DRAK_Cutlass_Black",
                    Health = 80, // out of range: the official schema says 0..1, so it is clamped, not read as percent
                    Flight = new VehicleFlight { Instruments = new VehicleFlightInstruments { Heading = 271.5f, QuantumFuel = 0.4f } },
                    Power = new VehiclePowerState { Powerplants = true, Engines = true, LifeSupport = true },
                },
            },
        }, DateTimeOffset.Now);
        var v = s.Current.Vehicle!;
        Assert.Equal(271.5f, v.Heading);
        Assert.Equal(1f, v.Health!.Value, 3);
        Assert.Equal(0.4f, v.QuantumFuel!.Value, 3);
        Assert.NotNull(v.PowerGroups);
        Assert.Contains("Weapons", v.PowerGroups!.Off());
        Assert.DoesNotContain("Engines", v.PowerGroups.Off());
    }

    [Fact]
    public void Events_carry_time_and_count_past_the_window()
    {
        var s = new ScTelemetryState();
        var at = new DateTimeOffset(2026, 12, 15, 6, 0, 0, TimeSpan.Zero);
        var f = new TelemetryStreamResponse { Events = new EventsFrame() };
        for (var i = 0; i < 25; i++) f.Events.Events.Add(new GameEvent { Type = GameEvent.Types.GameEventType.ActorDowned });
        s.Apply(f, at);
        Assert.Equal(25, s.Current.EventCount);
        Assert.All(s.Current.LastEvents, e => Assert.Equal(at, e.At));
        Assert.Equal(3, s.Current.EventsSince(22).Count);
        Assert.Equal(20, s.Current.EventsSince(0).Count);
        Assert.Empty(s.Current.EventsSince(25));
    }
}
