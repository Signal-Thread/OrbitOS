using OrbitOS.App.Services.Mining;
using OrbitOS.App.Services.ScreenReading;
using OrbitOS.App.Settings;
using OrbitOS.App.ViewModels;
using SignalThread.Orbit.GameLog;

namespace OrbitOS.App.Tests;

/// <summary>Reading the scanner's signature and the refinery's terminal. Their screens are laid out from descriptions, not from screenshots.</summary>
public sealed class MiningReadersTests
{
    private static ScreenLine At(string text, double x, double y) => new(text, x, y, x + 10 * text.Length, y + 20);

    [Theory]
    [InlineData("3,170", 3170)]
    [InlineData("◇ 12,680", 12680)]
    [InlineData("3170", 3170)]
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

    private static readonly ScreenLine[] Terminal =
    [
        At("ARC-L1 WIDE FOREST STATION", 40, 40), At("REFINEMENT CENTER", 700, 40),
        At("GOLD (RAW)", 100, 300), At("1,240", 300, 300), At("QUANTAINIUM", 100, 340), At("96 cSCU", 300, 340),
        At("TIME REMAINING", 100, 600), At("14h 53m", 300, 600),
        At("BEXALITE", 700, 300), At("512", 900, 300), At("TIME REMAINING", 700, 600), At("41m 35s", 900, 600),
    ];

    [Fact]
    public void Each_job_has_its_own_materials_and_time()
    {
        Assert.True(RefineryScreen.IsOpen(Terminal));
        var reading = RefineryScreen.Read(Terminal)!;
        Assert.Equal("Arc-L1 Wide Forest Station", reading.Station);
        Assert.Equal([new("Gold 1,240, Quantainium 96", new TimeSpan(14, 53, 0)), new("Bexalite 512", new TimeSpan(0, 41, 35))], reading.Jobs);
    }

    [Fact]
    public void A_job_without_a_time_makes_the_whole_read_uncertain()
    {
        Assert.Null(RefineryScreen.Read(Terminal.Where(l => l.Text != "41m 35s").ToArray()));
        Assert.Null(RefineryScreen.Read(Terminal.Where(l => !l.Text.StartsWith("TIME", StringComparison.Ordinal)).ToArray()));
        Assert.Null(RefineryScreen.Read(Terminal.Where(l => l is not { Text: "TIME REMAINING", Left: 700 }).ToArray()));
        Assert.Null(RefineryScreen.Read(Terminal.Where(l => !l.Text.StartsWith("ARC", StringComparison.Ordinal)).ToArray()));   // whose jobs?
        Assert.False(RefineryScreen.IsOpen([At("COMMODITIES", 0, 0)]));
    }

    [Theory]
    [InlineData("TIME REMAINING 14h53m", 893)]
    [InlineData("1d 2h", 1560)]
    [InlineData("12", null)]
    [InlineData("0m", null)]
    public void Times_are_read(string text, int? minutes)
        => Assert.Equal(minutes, RefineryScreen.Time(text)?.TotalMinutes is { } m ? (int)m : null);

    [Fact]
    public void A_job_that_was_missed_in_reading_is_kept()
    {
        var settings = new OrbitOSSettings();
        var now = new DateTimeOffset(2027, 1, 2, 12, 0, 0, TimeSpan.Zero);
        using var vm = new StarCitizenViewModel(() => settings) { Screen = new(new FakeScreen()), Clock = () => now };
        vm.NoteRefineryJobs(new("ARC-L1", [new("Gold", TimeSpan.FromMinutes(40)), new("Ice", TimeSpan.FromHours(20))]));
        now = now.AddMinutes(10);
        vm.NoteRefineryJobs(new("ARC-L1", [new("Gold 1,240", TimeSpan.FromMinutes(30))]));
        Assert.Equal(["Gold 1,240", "Ice"], settings.RefineryJobs.Select(j => j.Materials).Order());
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
        Assert.Equal(same ? 0 : 1, vm.RefineryLines.Count);
        Assert.Equal(same ? now : now.AddMinutes(1), Assert.Single(settings.RefineryJobs).DoneAt);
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
}
