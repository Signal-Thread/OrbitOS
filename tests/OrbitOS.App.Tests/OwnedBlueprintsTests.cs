using OrbitOS.App.Services.Blueprints;
using OrbitOS.App.Settings;
using OrbitOS.App.ViewModels;

namespace OrbitOS.App.Tests;

/// <summary>The list of blueprints the player has: from Game.log, the logs of earlier sessions, and by hand.</summary>
public sealed class OwnedBlueprintsTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 29, 12, 0, 0, TimeSpan.Zero);

    private readonly string _root = Directory.CreateTempSubdirectory("orbitos-owned-").FullName;

    public void Dispose() => Directory.Delete(_root, true);

    /// <summary>Writes a saved log that reports <paramref name="blueprints"/>, and returns the channel's Game.log path.</summary>
    private string SaveLog(string channel, string name, DateTimeOffset at, params string[] blueprints)
    {
        var folder = Directory.CreateDirectory(Path.Combine(_root, channel, "logbackups")).FullName;
        var file = Path.Combine(folder, name);
        File.WriteAllLines(file, blueprints.Select(b =>
            $"<{at.UtcDateTime:yyyy-MM-ddTHH:mm:ss.fffZ}> [Notice] <SHUDEvent_OnNotification> Added notification \"Received Blueprint: {b} <EM4>[BP]</EM4>: \" [29] to queue. New queue size: 1, MissionId: [00000000-0000-0000-0000-000000000000], ObjectiveId: [] [Team_CoreGameplayFeatures][Missions][Comms]")
            .Prepend("<2026-12-01T20:00:00.000Z> Log started"));
        File.SetLastWriteTimeUtc(file, at.UtcDateTime);
        return Path.Combine(_root, channel, "Game.log");
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Saved_logs_are_read_once()
    {
        SaveLog("LIVE", "b.log", T0.AddDays(1), "Karna Rifle");
        var path = SaveLog("LIVE", "a.log", T0, "Bolt", "LH86 \"Desert Shadow\" Pistol");

        var first = SavedLogBlueprints.Read(path, null, Ct);
        Assert.Equal([("Bolt", T0), ("LH86 \"Desert Shadow\" Pistol", T0), ("Karna Rifle", T0.AddDays(1))], first.Blueprints);
        Assert.Equal(T0.AddDays(1), first.ReadUpTo);

        Assert.Empty(SavedLogBlueprints.Read(path, first.ReadUpTo, Ct).Blueprints);
        SaveLog("LIVE", "c.log", T0.AddDays(2), "ADP Core");
        Assert.Equal("ADP Core", Assert.Single(SavedLogBlueprints.Read(path, first.ReadUpTo, Ct).Blueprints).Name);
    }

    [Theory]
    [InlineData("PTU", 0)]
    [InlineData("EPTU", 0)]
    [InlineData("HOTFIX", 1)]
    public void A_test_channel_says_nothing_about_the_live_character(string channel, int found)
        => Assert.Equal(found, SavedLogBlueprints.Read(SaveLog(channel, "a.log", T0, "Bolt"), null, Ct).Blueprints.Count);

    [Fact]
    public void No_saved_logs_is_fine()
        => Assert.Equal((0, null), SavedLogBlueprints.Read(Path.Combine(_root, "LIVE", "Game.log"), null, Ct) is var r ? (r.Blueprints.Count, r.ReadUpTo) : default);

    [Fact]
    public void One_taken_off_the_list_stays_off_until_it_is_received_again()
    {
        var entries = new List<OwnedBlueprint>();
        var saves = 0;
        var owned = new OwnedBlueprints(entries, () => saves++);
        owned.Received([("Bolt", T0)]);
        owned.Set("bolt", false, T0.AddHours(1));
        Assert.Empty(owned.Names);
        Assert.Equal(2, saves);

        owned.Received([("Bolt", T0)]);   // the same log line, read again
        Assert.False(owned.Has("Bolt"));
        Assert.Equal(2, saves);
        owned.Received([("Bolt", T0.AddHours(2))]);
        Assert.True(owned.Has("Bolt"));
        Assert.Single(entries);
    }

    [Fact]
    public void Not_owned_on_the_card_survives_a_new_scan_of_the_saved_logs_and_a_restart()
    {
        var received = DateTimeOffset.UtcNow.AddDays(-1);   // the card removes at the real time
        var log = SaveLog("LIVE", "a.log", received, "Bolt");
        var settings = new OrbitOSSettings();
        using (var vm = new StarCitizenViewModel(() => settings))
        {
            vm.ApplyLogEvent(new SignalThread.Orbit.GameLog.BlueprintReceived(received, "Bolt"));
            vm.Blueprints.RemoveOwnedCommand.Execute("Bolt");
            Assert.Empty(vm.Blueprints.Owned);
        }
        var saved = System.Text.Json.JsonSerializer.Deserialize<OrbitOSSettings>(System.Text.Json.JsonSerializer.Serialize(settings))!;
        new OwnedBlueprints(saved.OwnedBlueprints, () => { }).Received(SavedLogBlueprints.Read(log, null, Ct).Blueprints);
        using var restarted = new StarCitizenViewModel(() => saved);
        Assert.Empty(restarted.Blueprints.Owned);
    }

    [Fact]
    public void The_card_adds_and_removes_by_hand()
    {
        var settings = new OrbitOSSettings { WantedBlueprints = [new() { Name = "Karna Rifle" }] };
        using var vm = new StarCitizenViewModel(() => settings);
        var card = vm.Blueprints;
        Assert.Equal("OWNED (0)", card.OwnedTitle);
        card.OwnedQuery = "karna rifle";
        Assert.Contains("Karna Rifle", card.Offers);

        card.AddOwnedCommand.Execute("Karna Rifle");
        Assert.Equal("OWNED (1)", card.OwnedTitle);
        Assert.Equal(["Karna Rifle"], card.Owned);
        Assert.DoesNotContain("Karna Rifle", card.Offers);
        Assert.True(card.Wanted.Single().Have);

        // The tick on a chosen blueprint and the list are the same thing.
        card.Wanted.Single().Have = false;
        Assert.Empty(card.Owned);
        card.AddOwnedCommand.Execute("Karna Rifle");
        card.RemoveOwnedCommand.Execute("Karna Rifle");
        Assert.False(card.Wanted.Single().Have);
    }

    [Fact]
    public void Blueprints_ticked_before_there_was_a_list_are_on_it()
    {
        var settings = new OrbitOSSettings { WantedBlueprints = [new() { Name = "Bolt", Have = true }, new() { Name = "ADP Core" }] };
        using var vm = new StarCitizenViewModel(() => settings);
        Assert.Equal(["Bolt"], vm.Blueprints.Owned);
        Assert.Equal("Bolt", Assert.Single(settings.OwnedBlueprints).Name);
    }

    [Fact]
    public void A_dismissed_blueprint_is_not_asked_about_again()
    {
        using var vm = new StarCitizenViewModel(() => new OrbitOSSettings());
        vm.Blueprints.NoteSeen("Bolt");
        vm.Blueprints.DismissSeenCommand.Execute("Bolt");
        vm.Blueprints.NoteSeen("Bolt");
        Assert.False(vm.Blueprints.HasSeen);
        Assert.Empty(vm.Blueprints.Owned);
    }
}
