using SignalThread.Orbit.GameLog;

namespace SignalThread.Orbit.Tests.GameLog;

/// <summary>Party lines as Star Citizen 5.0 writes them (names and ids replaced).</summary>
public sealed class PartyTests
{
    private const string Self = "100", Wing = "200", Third = "300";

    private readonly GameLogParser _parser = new();
    private readonly StarCitizenSession _session = new();
    private readonly List<GameLogEvent> _events = [];
    private int _second;

    private void Feed(string text)
    {
        foreach (var line in text.Split('\n'))
        foreach (var e in _parser.Feed(line))
        {
            _events.Add(e);
            _session.Apply(e);
        }
    }

    private string Stamp => $"<2026-12-29T01:{_second / 60:00}:{_second % 60:00}.000Z>";

    /// <summary>A notification with its echo; every physical line carries the timestamp.</summary>
    private void Notify(string text)
    {
        _second++;
        var stamped = text.Replace("\n", "\n" + Stamp + " ");
        Feed($"{Stamp} [Notice] <SHUDEvent_OnNotification> Added notification \"{stamped}: \" [4] to queue. New queue size: 1, "
             + "MissionId: [00000000-0000-0000-0000-000000000000], ObjectiveId: [] [Team_CoreGameplayFeatures][Missions][Comms]\n"
             + $"{Stamp}    \"{stamped}: \" [4]");
    }

    private void Login() => Feed($"{Stamp} [Notice] <Expect Incoming Connection> session=1 node_id=2 nickname=\"TestPilot\" playerGEID={Self} [Team_Network][Network][Gateway]");

    private void Marker(string id, string verb = "RWES> Streamed in")
    {
        _second++;
        Feed($"{Stamp} [Notice] <CPartyMarkerComponent {verb} party marker id 990. TrackedEntityId: {id} [Team_GameServices][EntitySubscription]");
    }

    private void KillBy(string name, string id) => Feed(
        $"{Stamp} [Notice] <Vehicle Destroyed> Vehicle 'ORIG_100i_11' [11] class 'ORIG_100i' (owner player [0], driver [0]) destroyed: reason [Combat] level [0] -> [2] flags [1] killer '{name}' [{id}]");

    [Fact]
    public void Creating_a_party_puts_the_player_in_one()
    {
        Assert.False(_session.InParty);
        Notify("You have created\nparty");
        Assert.True(_session.InParty);
        Assert.Equal(0, _session.PartyOthers);
        Assert.Equal(PartyChange.Created, Assert.Single(_events.OfType<PartyChanged>()).Change);
        Assert.Empty(_events.OfType<HudNotification>());
    }

    [Fact]
    public void Joining_on_an_invite_names_who_sent_it()
    {
        Notify("WingOne\nParty Invite Received: Accept Invitation?");
        Assert.False(_session.InParty);
        Notify("You have joined\nparty");
        Assert.True(_session.InParty);
        Assert.Equal(["WingOne"], _session.Party);
    }

    [Fact]
    public void An_old_invite_does_not_name_a_member()
    {
        Notify("WingOne\nParty Invite Received: Accept Invitation?");
        _second += 600;
        Notify("You have joined\nparty");
        Assert.True(_session.InParty);
        Assert.Empty(_session.Party);
    }

    [Fact]
    public void Members_come_and_go()
    {
        Notify("You have created\nparty");
        Notify("New Member Joined\nWingOne has joined the party.");
        Assert.Equal(["WingOne"], _session.Party);
        Notify("Member Left\nWingOne has left the party.");
        Assert.Empty(_session.Party);
        Assert.Contains("WingOne", _session.PartyLeftAt.Keys);
        Assert.True(_session.InParty);
    }

    [Theory]
    [InlineData("You have left the party.\n")]
    [InlineData("Party Disbanded\nThe party has been disbanded.")]
    public void Leaving_or_disbanding_ends_the_party(string text)
    {
        Login();
        Notify("You have created\nparty");
        Notify("New Member Joined\nWingOne has joined the party.");
        Marker(Wing);
        Notify(text);
        Assert.False(_session.InParty);
        Assert.Empty(_session.Party);
        Assert.Equal(0, _session.PartyOthers);
    }

    [Fact]
    public void A_ship_channel_is_not_a_party()
    {
        Notify("You have joined channel 'Drake Cutlass Black : TestPilot'.\n");
        Notify("New Member Joined\nWingOne has joined the channel 'Drake Cutlass Black : TestPilot'.");
        Assert.False(_session.InParty);
        Notify("You have created\nparty");
        Notify("New Member Joined\nWingOne has joined the party.");
        Notify("Member Left\nWingOne has left the channel 'Drake Cutlass Black : TestPilot'.");
        Assert.Equal(["WingOne"], _session.Party);
    }

    [Fact]
    public void Markers_show_a_party_from_before_the_log()
    {
        Login();
        Marker(Self);
        Assert.True(_session.InParty);
        Assert.Equal(0, _session.PartyOthers);
        Marker(Wing);
        Marker(Wing);
        Assert.Equal(1, _session.PartyOthers);
    }

    [Fact]
    public void An_unloaded_marker_does_not_mean_someone_left()
    {
        Login();
        Marker(Wing);
        Marker(Wing, "UFES> Streaming out");
        Assert.True(_session.InParty);
        Assert.Equal(1, _session.PartyOthers);
    }

    [Fact]
    public void Markers_are_not_counted_while_the_players_own_id_is_unknown()
    {
        Marker(Self);
        Assert.True(_session.InParty);
        Assert.Equal(0, _session.PartyOthers);
    }

    [Fact]
    public void A_named_member_and_their_marker_count_once()
    {
        Login();
        Notify("You have created\nparty");
        Notify("New Member Joined\nWingOne has joined the party.");
        Marker(Wing);
        Assert.Equal(1, _session.PartyOthers);
        Marker(Third);
        Assert.Equal(2, _session.PartyOthers);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_line_with_name_and_id_names_the_member(bool killFirst)
    {
        Login();
        if (killFirst) KillBy("WingOne", Wing);
        Marker(Wing);
        if (!killFirst) KillBy("WingOne", Wing);
        KillBy("Stranger", "999");
        Assert.Equal(["WingOne"], _session.Party);
        Assert.Equal(1, _session.PartyOthers);
        Assert.Empty(_session.PartyJoinedAt); // the log does not say when
        Notify("Member Left\nWingOne has left the party.");
        Assert.Equal(0, _session.PartyOthers);
    }

    [Fact]
    public void Someone_leaving_without_a_known_id_keeps_the_count_a_minimum()
    {
        Login();
        Marker(Wing);
        Marker(Third);
        Notify("Member Left\nWingOne has left the party.");
        Assert.True(_session.InParty);
        Assert.InRange(_session.PartyOthers, 0, 1);
    }

    [Fact]
    public void A_new_log_starts_without_a_party()
    {
        Login();
        Marker(Wing);
        _session.Apply(new LogStarted(DateTimeOffset.UnixEpoch));
        Assert.False(_session.InParty);
        Assert.Equal(0, _session.PartyOthers);
    }
}
