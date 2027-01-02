using OrbitOS.App.Services;
using OrbitOS.App.Services.Mining;
using OrbitOS.App.Services.ScreenReading;
using OrbitOS.App.Settings;
using OrbitOS.App.ViewModels;
using SignalThread.Orbit.GameLog;
using SignalThread.Orbit.Telemetry;

namespace OrbitOS.App.Tests;

/// <summary>Reading the scanner's signature and the refinery's terminal. The refinery is laid out as on screenshots of 4.10.</summary>
public sealed class MiningReadersTests
{
    private static ScreenLine At(string text, double x, double y) => new(text, x, y, x + 10 * text.Length, y + 20);

    [Theory]
    [InlineData("3,170", 3170)]
    [InlineData("◇ 12,680", 12680)]
    [InlineData("3170", 3170)]
    [InlineData("2 3,170", 3170)]     // the icon, read as a digit
    [InlineData("3.,170", 3170)]
    [InlineData("3,170 m", null)]     // a distance
    [InlineData("-3,170", null)]
    [InlineData("3,171", null)]       // no ore has it
    [InlineData("STRONG", null)]
    public void Only_a_number_that_an_ore_explains_is_a_signature(string text, int? expected)
        => Assert.Equal(expected, SignaturePage.Signature([At("SCANNING", 0, 0), At(text, 50, 50)]));

    [Fact]
    public void Two_different_signatures_are_no_answer()
        => Assert.Null(SignaturePage.Signature([At("3,170", 0, 0), At("3,585", 200, 0)]));

    [Fact]
    public void The_scanner_is_looked_at_only_while_scanning_or_mining()
    {
        var page = new SignaturePage();
        var screen = new FakeScreen { Top = [At("3,170", 0, 0)] };
        Assert.False(page.Look(screen, CancellationToken.None));
        Assert.Empty(screen.Asked);

        page.Scanning = true;
        page.Look(screen, CancellationToken.None);
        Assert.False(page.TryTake(out _));
        page.Look(screen, CancellationToken.None);
        Assert.True(page.TryTake(out var rock));
        Assert.Equal(3170, rock.Signature);
        // It flickers while the view moves; that is not a new one.
        screen.Top = [];
        page.Look(screen, CancellationToken.None);
        screen.Top = [At("3,170", 0, 0)];
        page.Look(screen, CancellationToken.None);
        page.Look(screen, CancellationToken.None);
        Assert.False(page.TryTake(out _));
    }

    /// <summary>A panel of the terminal as it is laid out in the game: each material with its quality, yield, to do and done.</summary>
    private static IEnumerable<ScreenLine> Panel(double x, string? time, params string[] rows) =>
    [
        At(time is null ? "COMPLETED" : "PROCESSING", x + 200, 100), At("WORK ORDER", x, 130), At("MATERIALS YIELDED (CSCU)", x, 180), At("QUALITY YIELD", x + 250, 180),
        .. rows.SelectMany((r, i) => r.Split('/').Select((t, c) => At(t, c == 0 ? x + 20 : x + 110 + 50 * c, 220 + 40 * i))),
        .. time is null ? [At("// RESULTS", x, 570), At("WORK ORDER COMPLETE", x + 50, 600)] : new[] { At("// PROCESSING", x, 570), At("TIME REMAINING", x, 600), At(time, x + 250, 600) },
    ];

    private static readonly ScreenLine[] Terminal =
    [
        At("CRU-L1 AMBITIOUS DREAM STATION", 40, 40), At("REFINEMENT CENTER", 700, 40), At("Gold (Ore)", 20, 220), At("-6%", 250, 220),
        .. Panel(400, null, "QUARTZ/330/264"),
        .. Panel(800, "11m 24s", "TITANIUM/516/24/3/21", "AGRICIUM/346/253/30/224", "AGRICIUM/667/1,031/4/27", "GOLD/575/8/2", "TIN/575/9,999,999,999/2/2"),
        .. Panel(1200, null, "SILICON/510/16"),
        .. Panel(1600, "1h 19m", "BEXALITE/512/40/40/0"),
        At("QUAR", 2000, 220), At("TIME REMA", 2000, 600),   // the edge of the terminal
    ];

    [Fact]
    public void Each_job_has_its_own_materials_and_time()
    {
        Assert.True(RefineryScreen.IsOpen(Terminal));
        var reading = RefineryScreen.Read(Terminal)!;
        Assert.Equal("Cru-L1 Ambitious Dream Station", reading.Station);
        // Gold lacks a number, and Tin has one misread, so there is no telling which of them is the yield.
        Assert.Equal([new("Titanium 24 cSCU, Agricium 1,284 cSCU, Gold, Tin", new TimeSpan(0, 11, 24)), new("Bexalite 40 cSCU", new TimeSpan(1, 19, 0))], reading.Jobs);
    }

    [Fact]
    public void A_job_without_a_time_makes_the_whole_read_uncertain()
    {
        Assert.Null(RefineryScreen.Read(Terminal.Where(l => l.Text != "1h 19m").ToArray()));
        Assert.Null(RefineryScreen.Read(Terminal.Where(l => !l.Text.StartsWith("TIME", StringComparison.Ordinal)).ToArray()));
        Assert.Null(RefineryScreen.Read(Terminal.Where(l => l is not { Text: "TIME REMAINING", Left: 1600 }).ToArray()));
        Assert.Null(RefineryScreen.Read(Terminal.Where(l => !l.Text.StartsWith("CRU", StringComparison.Ordinal)).ToArray()));   // whose jobs?
        Assert.False(RefineryScreen.IsOpen([At("COMMODITIES", 0, 0)]));
        // All of the next job's TIME REMAINING is missed, so its materials would pass for this one's.
        Assert.Null(RefineryScreen.Read([.. Terminal[..2], .. Panel(400, "11m 24s", "GOLD/575/8/2/1"), .. Panel(800, "1h 19m", "ICE/512/40/40/0").Where(l => l.Top < 600)]));
    }

    [Fact]
    public void A_time_that_is_read_in_pieces_is_read_whole_or_not_at_all()
    {
        ScreenLine[] job = [.. Terminal[..2], .. Panel(400, "1h", "GOLD/575/8/2/1"), At("19m", 700, 600)];
        Assert.Equal(new TimeSpan(1, 19, 0), Assert.Single(RefineryScreen.Read(job)!.Jobs).Left);
        Assert.Null(RefineryScreen.Read(job.Where(l => l.Text != "19m").ToArray()));
    }

    [Theory]
    [InlineData("TIME REMAINING 14h53m", 893)]
    [InlineData("1d 2h", 1560)]
    [InlineData("12", null)]
    [InlineData("l1m 42s", null)]   // eleven minutes, not none
    [InlineData("1 1m 42s", null)]
    [InlineData("0m", null)]
    [InlineData("1h", null)]        // the minutes were missed
    [InlineData("1h 42s", null)]
    [InlineData("1h 79m", null)]
    public void Times_are_read(string text, int? minutes)
        => Assert.Equal(minutes, RefineryScreen.Time(text)?.TotalMinutes is { } m ? (int)m : null);

    [Fact]
    public void A_job_that_is_scrolled_away_is_kept()
    {
        var settings = new OrbitOSSettings();
        var now = new DateTimeOffset(2027, 1, 2, 12, 0, 0, TimeSpan.Zero);
        using var vm = new StarCitizenViewModel(() => settings) { Screen = new(new FakeScreen()), Clock = () => now };
        vm.NoteRefineryJobs(new("ARC-L1", [new("Gold", TimeSpan.FromMinutes(40)), new("Ice", TimeSpan.FromHours(20))]));
        now = now.AddMinutes(10);
        vm.NoteRefineryJobs(new("ARC-L1", [new("Gold 1,240", TimeSpan.FromMinutes(30)), new("Tin", TimeSpan.FromHours(2))]));
        Assert.Equal(["Gold 1,240", "Ice", "Tin"], settings.RefineryJobs.Select(j => j.Materials).Order());
    }

    [Theory]
    [InlineData("Ice", "Gold 1,240 cSCU", "Ice 96 cSCU")]   // the amount was missed
    [InlineData("", "Gold 1,240 cSCU", "Ice 96 cSCU")]
    [InlineData("Tin", "Gold 1,240 cSCU", "Ice 96 cSCU", "Tin")]
    public void Jobs_that_are_done_at_the_same_time_are_told_apart_by_their_ores(string read, params string[] expected)
    {
        var settings = new OrbitOSSettings();
        using var vm = new StarCitizenViewModel(() => settings) { Screen = new(new FakeScreen()), Clock = () => new DateTimeOffset(2027, 1, 2, 12, 0, 0, TimeSpan.Zero) };
        vm.NoteRefineryJobs(new("ARC-L1", [new("Gold 1,240 cSCU", TimeSpan.FromMinutes(40)), new("Ice 96 cSCU", TimeSpan.FromMinutes(40))]));
        vm.NoteRefineryJobs(new("ARC-L1", [new(read, TimeSpan.FromMinutes(40))]));
        Assert.Equal(expected, settings.RefineryJobs.Select(j => j.Materials).Order());
    }

    [Theory]
    [InlineData("Gold 200 cSCU", 40, "Gold 100 cSCU", "Gold 200 cSCU")]                     // the other one is scrolled away
    [InlineData("Gold", 40, "Gold 100 cSCU", "Gold 200 cSCU")]                              // either of them
    [InlineData("Gold 300 cSCU", 40, "Gold 100 cSCU", "Gold 200 cSCU", "Gold 300 cSCU")]    // neither
    [InlineData("", 41, "Gold 100 cSCU", "Gold 200 cSCU")]                                  // no telling
    public void A_job_on_the_list_is_replaced_only_by_itself(string read, int minutes, params string[] expected)
    {
        var settings = new OrbitOSSettings();
        var now = new DateTimeOffset(2027, 1, 2, 12, 0, 0, TimeSpan.Zero);
        using var vm = new StarCitizenViewModel(() => settings) { Screen = new(new FakeScreen()), Clock = () => now };
        vm.NoteRefineryJobs(new("ARC-L1", [new("Gold 100 cSCU", TimeSpan.FromMinutes(40)), new("Gold 200 cSCU", TimeSpan.FromMinutes(40))]));
        vm.NoteRefineryJobs(new("ARC-L1", [new(read, TimeSpan.FromMinutes(minutes))]));
        Assert.Equal(expected, settings.RefineryJobs.Select(j => j.Materials).Order());
        Assert.All(settings.RefineryJobs, j => Assert.Equal(now.AddMinutes(40), j.DoneAt));
    }

    [Theory]
    [InlineData("A Refinery Work Order has been Completed at Levski", false)]
    [InlineData("A Refinery Work Order has been Completed at ARC-L1 Wide Forest Station", true)]
    [InlineData("Refinery work order completed", true)]
    public void A_message_about_another_station_is_not_about_a_job_on_the_list(string text, bool same)
    {
        var settings = new OrbitOSSettings();
        var now = new DateTimeOffset(2027, 1, 2, 12, 0, 0, TimeSpan.Zero);
        using var vm = new StarCitizenViewModel(() => settings) { Screen = new(new FakeScreen()), Clock = () => now };
        vm.NoteRefineryJobs(new("ARC-L1", [new("Gold", TimeSpan.FromMinutes(1))]));
        vm.ApplyLogEvent(new HudNotification(now, text, null));
        Assert.Equal(same ? 0 : 1, vm.RefineryOrders.Count);
        Assert.Equal(same ? now : now.AddMinutes(1), Assert.Single(settings.RefineryJobs).DoneAt);
    }

    [Fact]
    public void A_message_about_several_orders_is_listed_beside_the_job_on_the_list()
    {
        var settings = new OrbitOSSettings();
        var now = new DateTimeOffset(2027, 1, 2, 12, 0, 0, TimeSpan.Zero);
        using var vm = new StarCitizenViewModel(() => settings) { Screen = new(new FakeScreen()), Clock = () => now };
        vm.NoteRefineryJobs(new("ARC-L1", [new("Gold", TimeSpan.FromMinutes(1))]));
        vm.ApplyLogEvent(new HudNotification(now, "2 Refinery Work Orders have been Completed at ARC-L1", null));
        Assert.Single(vm.RefineryOrders);   // the list knows one of them
    }

    [Fact]
    public void A_job_taken_off_the_list_does_not_come_back_as_an_order_when_the_log_is_read_again()
    {
        var settings = new OrbitOSSettings();
        var now = new DateTimeOffset(2027, 1, 2, 12, 0, 0, TimeSpan.Zero);
        var notice = new HudNotification(now, "A Refinery Work Order has been Completed at ARC-L1", null);
        StarCitizenViewModel Start() => new(() => settings) { Screen = new(new FakeScreen()), Clock = () => now };
        using (var vm = Start())
        {
            vm.NoteRefineryJobs(new("ARC-L1", [new("Gold", TimeSpan.FromMinutes(1))]));
            vm.ApplyLogEvent(notice);
            vm.CheckRefineryJobs();
            vm.RemoveRefineryJobCommand.Execute(Assert.Single(vm.RefineryJobs));
        }
        using var restarted = Start();
        restarted.ApplyLogEvent(notice);
        Assert.Empty(restarted.RefineryOrders);
    }

    private sealed class NoTelemetry : ITelemetryStream
    {
        public ScTelemetryStatus Status => ScTelemetryStatus.Connecting;
        public ScTelemetrySnapshot Snapshot => ScTelemetrySnapshot.Empty;
        public string? LastError => null;
        public Task RunAsync(CancellationToken ct) => Task.CompletedTask;
    }

    [Theory]
    [InlineData("LIVE", 0)]
    [InlineData("PTU", 1)]
    public void A_message_on_a_test_server_is_not_about_a_job_on_the_list(string channel, int listed)
    {
        var settings = new OrbitOSSettings();
        var now = new DateTimeOffset(2027, 1, 2, 12, 0, 0, TimeSpan.Zero);
        using var vm = new StarCitizenViewModel(() => settings) { Screen = new(new FakeScreen()), Clock = () => now };
        vm.NoteRefineryJobs(new("ARC-L1", [new("Gold", TimeSpan.FromMinutes(1))]));
        vm.Feeds.OpenTelemetry = _ => new NoTelemetry();
        vm.Feeds.FindGameLog = _ => Path.Combine(Path.GetTempPath(), "no-such-game", channel, "Game.log");
        vm.Feeds.Start();
        vm.ApplyLogEvent(new HudNotification(now, "A Refinery Work Order has been Completed at ARC-L1", null));
        Assert.Equal(listed, vm.RefineryOrders.Count);
        Assert.Equal(now.AddMinutes(listed), Assert.Single(settings.RefineryJobs).DoneAt);
    }

    [Fact]
    public void A_job_is_announced_once_when_it_is_done()
    {
        var settings = new OrbitOSSettings();
        var said = new List<(string Text, bool Spoken)>();
        var now = new DateTimeOffset(2027, 1, 2, 12, 0, 0, TimeSpan.Zero);
        using var vm = new StarCitizenViewModel(() => settings) { Screen = new(new FakeScreen()), Announce = (t, s) => said.Add((t, s)), Clock = () => now };

        vm.NoteRefineryJobs(new("ARC-L1", [new("Gold 1,240", TimeSpan.FromMinutes(40))]));
        now = now.AddMinutes(10);
        vm.NoteRefineryJobs(new("ARC-L1", [new("Gold 1,240", TimeSpan.FromMinutes(30)), new("Ice", TimeSpan.FromHours(20))]));
        Assert.Equal(2, settings.RefineryJobs.Count);   // the same terminal again, not two more jobs
        vm.CheckRefineryJobs();
        Assert.Empty(said);

        now = now.AddMinutes(31);
        vm.CheckRefineryJobs();
        vm.CheckRefineryJobs();
        Assert.Equal([("Refinery job done at ARC-L1: Gold 1,240", true)], said);
        Assert.Equal([true, false], vm.RefineryJobs.Select(j => j.IsDone));

        // The finished one stays until it is taken off the list; one that was done long before OrbitOS started is not news.
        now = now.AddHours(21);
        vm.CheckRefineryJobs();
        Assert.Single(said);
        vm.RemoveRefineryJobCommand.Execute(vm.RefineryJobs[0]);
        Assert.Equal("Ice", Assert.Single(settings.RefineryJobs).Materials);
    }

    [Theory]
    [InlineData("4.2/13.0 SCU", 4, 13)]
    [InlineData("12.9/13.0 SCU", 12, 13)]
    [InlineData("11.5/11.5 SCU", 12, 12)]    // full
    [InlineData("42/13.0 SCU", null, null)]  // a point that was missed
    [InlineData("14.0/13.0 SCU", null, null)]
    public void The_depot_is_read_off_the_salvage_view(string text, int? filled, int? capacity)
    {
        var read = DepotPage.Depot([At("0.0/99.0 SCU", 300, 10), At("DEPOT", 100, 50), At(text, 300, 50), At("FILLER STATION READY", 100, 100)]);
        Assert.Equal((filled, capacity), (read?.Filled, read?.Capacity));
    }

    [Fact]
    public void The_screen_is_only_looked_at_for_the_depot_while_salvaging()
    {
        var screen = new FakeScreen { Rest = [At("DEPOT", 100, 50), At("4.2/13.0 SCU", 300, 50)] };
        var page = new DepotPage();
        Assert.False(page.Look(screen, TestContext.Current.CancellationToken));
        Assert.Empty(screen.Asked);
        page.Salvaging = true;
        Assert.True(page.Look(screen, TestContext.Current.CancellationToken));
        page.Look(screen, TestContext.Current.CancellationToken);
        Assert.True(page.TryTake(out var depot));
        Assert.Equal(new(4, 13), depot);
    }

    [Fact]
    public void A_full_depot_is_said_once()
    {
        var said = new List<string>();
        using var vm = new StarCitizenViewModel(() => new OrbitOSSettings { ReadSalvageDepot = true }) { Screen = new(new FakeScreen()), Announce = (t, _) => said.Add(t) };
        foreach (var filled in new[] { 12, 13, 13 }) vm.NoteDepot(new(filled, 13));
        Assert.Equal("13 of 13 SCU (100%)", vm.SalvageDepot);
        Assert.Equal(["Salvage depot full: 13 SCU"], said);
    }
}
