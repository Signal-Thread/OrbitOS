using OrbitOS.App.Settings;
using OrbitOS.App.ViewModels;
using SignalThread.Orbit.GameLog;
using SignalThread.Orbit.Telemetry;

namespace OrbitOS.App.Tests;

/// <summary>What the Party card says about a party the log only partly describes.</summary>
public sealed class PartyCardTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 29, 1, 12, 5, TimeSpan.Zero);
    private readonly StarCitizenViewModel _vm = new(() => new OrbitOSSettings(), () => false);

    public void Dispose() => _vm.Dispose();

    private void Show(GameLogEvent e)
    {
        _vm.ApplyLogEvent(e);
        _vm.ShowLiveSnapshot(ScTelemetrySnapshot.Empty); // the cards are redrawn from both feeds
    }

    [Fact]
    public void Says_solo_only_outside_a_party()
    {
        Show(new EnteredUniverse(T0));
        Assert.Equal("Solo", _vm.PartySummary);
        Show(new PartyChanged(T0, PartyChange.Created));
        Assert.Equal("In a party", _vm.PartySummary);
        Show(new PartyChanged(T0.AddMinutes(1), PartyChange.Disbanded));
        Assert.Equal("Solo", _vm.PartySummary);
    }

    [Fact]
    public void Lists_named_and_unnamed_members()
    {
        Show(new PartyMemberChanged(T0, "WingOne", true));
        Show(new PartyMarkerSeen(T0, "200", false));
        Show(new PartyMarkerSeen(T0, "300", false));
        Assert.Equal("In a party with 2+ others", _vm.PartySummary);
        Assert.StartsWith("● WingOne", _vm.PartyLines[0]);
        Assert.Equal("● 1 not named in the log yet", _vm.PartyLines[1]);
    }
}
