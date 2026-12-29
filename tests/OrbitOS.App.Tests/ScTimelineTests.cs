using OrbitOS.App.Services;
using SignalThread.Orbit.GameLog;

namespace OrbitOS.App.Tests;

public sealed class ScTimelineTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 29, 12, 0, 0, TimeSpan.Zero);
    private readonly ScTimeline _timeline = new();

    private IEnumerable<string> Texts => _timeline.Newest(100).Select(x => x.Text);

    [Fact]
    public void Entries_are_newest_first_whatever_order_they_arrive_in()
    {
        _timeline.Add(T0, "one");
        _timeline.Add(T0.AddMinutes(2), "three");
        _timeline.Add(T0.AddMinutes(1), "two");
        Assert.Equal(["three", "two", "one"], Texts);
        Assert.Equal(["three"], _timeline.Newest(1).Select(x => x.Text));
    }

    [Fact]
    public void One_death_is_one_entry_and_names_the_killer_when_known()
    {
        _timeline.Add(T0, "Died");
        _timeline.Add(new PlayerDied(T0.AddSeconds(3), "Pilot", null) { Killer = "Raider", KilledByPlayer = true });
        _timeline.Add(T0.AddSeconds(5), "Died");
        Assert.Equal(["Killed by Raider"], Texts);
        _timeline.Add(T0.AddMinutes(1), "Died");
        Assert.Equal(["Died", "Killed by Raider"], Texts);
    }

    [Fact]
    public void What_the_other_feed_reported_already_is_left_out()
    {
        _timeline.AddOnce("armistice", T0, "Entered armistice zone", fromTelemetry: false);
        _timeline.AddOnce("armistice", T0.AddSeconds(30), "Armistice zone", fromTelemetry: true);
        Assert.Equal(["Entered armistice zone"], Texts);
        Assert.True(_timeline.LogReported("armistice", T0.AddSeconds(30)));
        Assert.False(_timeline.LogReported("armistice", T0.AddSeconds(60)));

        _timeline.AddOnce("armistice", T0.AddSeconds(61), "Armistice zone", fromTelemetry: true);
        _timeline.AddOnce("arrived", T0.AddSeconds(70), "Arrived", fromTelemetry: true);
        Assert.Equal(["Arrived", "Armistice zone", "Entered armistice zone"], Texts);
        Assert.False(_timeline.LogReported("arrived", T0.AddSeconds(70)));
    }

    [Fact]
    public void A_new_log_drops_what_was_before_it_and_a_new_session_everything()
    {
        _timeline.AddOnce("arrived", T0, "Arrived", fromTelemetry: false);
        _timeline.AddOnce("armistice", T0.AddMinutes(1), "Armistice zone", fromTelemetry: true);
        _timeline.StartLog(T0.AddSeconds(50));
        Assert.Equal(["Armistice zone"], Texts);
        Assert.False(_timeline.LogReported("arrived", T0));

        // The log, read from its beginning, tells of the same moment.
        _timeline.AddOnce("armistice", T0.AddSeconds(61), "Entered armistice zone", fromTelemetry: false);
        Assert.Equal(["Armistice zone"], Texts);

        _timeline.Clear();
        Assert.Empty(Texts);
        _timeline.AddOnce("armistice", T0.AddSeconds(61), "Entered armistice zone", fromTelemetry: false);
        Assert.Equal(["Entered armistice zone"], Texts);
    }
}
