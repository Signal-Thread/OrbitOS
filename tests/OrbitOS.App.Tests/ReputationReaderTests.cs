using OrbitOS.App.Services.Reputation;
using OrbitOS.App.Services.ScreenReading;
using OrbitOS.App.Settings;
using OrbitOS.App.ViewModels;
using SkiaSharp;

namespace OrbitOS.App.Tests;

/// <summary>
/// Reading the ranks off the reputation page. The pages are drawn here: bars where the game draws them, and lines as the
/// text recognition returns them (no text in the picture, so no font is needed).
/// </summary>
public sealed class ReputationReaderTests
{
    private const int Height = 1440;   // of the window; the page is 65% of it
    private static readonly SKColor Green = new(185, 255, 205), Grey = new(70, 100, 125), White = new(250, 245, 235), LightBlue = new(190, 220, 255);
    private static readonly ScreenLine[] Tabs = [new("CAREER", 10, 10, 90, 30), new("DOSSIER", 120, 10, 210, 30)];

    /// <summary>A page with one ladder: each rank's lines, with what it unlocks after a "|", and how far its bar is lit.</summary>
    private static (SKBitmap Picture, ScreenLine[] Lines) Page(string faction, string section, params (string Label, double Lit)[] ranks)
    {
        var picture = new SKBitmap(1310, 936);
        using var canvas = new SKCanvas(picture);
        canvas.Clear(new SKColor(20, 30, 35));
        var lines = new List<ScreenLine> { new(faction, 27, 30, 500, 86), new("NEUTRAL", 27, 95, 148, 125), new(section, 41, 195, 300, 233) };
        for (var i = 0; i < ranks.Length; i++)
        {
            float x = 60 + i % 4 * 324, y = 435 + i / 4 * 330;
            Fill(Grey, x, y, 175, 7);
            Fill(Green, x, y, (float)(175 * ranks[i].Lit), 7);
            y += 10;
            var colour = White;
            foreach (var line in ranks[i].Label.Split('/'))
            {
                var text = line;
                if (line[0] == '|') (text, colour) = (line[1..], LightBlue);
                Fill(colour, x, y + 4, 20, 14);
                lines.Add(new(text, x - 4, y, x + 11 * text.Length, y + 26));
                y += 21;
            }
        }
        return (picture, [.. lines]);

        void Fill(SKColor colour, float x, float y, float width, float height)
        {
            using var paint = new SKPaint { Color = colour };
            canvas.DrawRect(x, y, width, height, paint);
        }
    }

    private static ReputationReading? Read((SKBitmap Picture, ScreenLine[] Lines) page)
    {
        using var picture = page.Picture;
        return ReputationScreen.Read(picture, page.Lines, ReputationLadders.Default);
    }

    private static (string, double)[] Hunter(double probationary, double junior, double member) =>
    [
        ("NOT ELIGIBLE", 0), ("APPLICANT", 1), ("PROBATIONARY/GUILD MEMBER/|ADDITIONAL/|CONTRACTS", probationary), ("JUNIOR GUILD/MEMBER/|ADDITIONAL", junior),
        ("GUILD MEMBER", member), ("SENIOR GUILD/MEMBER", 0), ("VETERAN GUILD/MEMBER", 0), ("GUILD/STEWARD", 0),
    ];

    [Fact]
    public void The_rank_is_the_last_one_with_green_in_its_bar()
    {
        var reading = Read(Page("BOUNTY HUNTERS GUILD", "BOUNTY HUNTING", Hunter(1, 0.5, 0)))!;
        Assert.Equal("Bounty Hunters Guild", reading.Faction);
        var standing = Assert.Single(reading.Standings);
        Assert.Equal(("Bounty Hunting", "Junior Guild Member", "Guild Member", 1050, 2100), (standing.Section, standing.Rank, standing.Next, standing.RankAt, standing.NextAt));
        Assert.Equal(0.5, standing.Progress, 0.02);
    }

    [Fact]
    public void A_ladder_that_is_not_in_the_list_is_read_without_points_and_without_what_a_rank_unlocks()
    {
        var reading = Read(Page("HEADHUNTERS", "@REPSCOPE_SHIPCOMBAT_HEADHUNTERS_NAME",
            ("NOT ELIGIBLE", 0), ("APPLICANT", 1), ("RANK I/|DRAKE GOLEM", 1), ("RANK II/|ARGO MOLE", 0.25), ("RANK III", 0)))!;
        var standing = Assert.Single(reading.Standings);
        Assert.Equal(("Ship Combat", "Rank II", "Rank III", (int?)null), (standing.Section, standing.Rank, standing.Next, standing.NextAt));
    }

    [Fact]
    public void The_number_of_a_rank_can_come_apart_from_it()
    {
        var (picture, lines) = Page("HEADHUNTERS", "SHIP COMBAT", ("APPLICANT", 1), ("RANK", 0.5), ("RANK II", 0));
        var rank = lines.Single(l => l.Text == "RANK");
        var reading = Read((picture, [.. lines, new("I", rank.Right + 6, rank.Top, rank.Right + 12, rank.Bottom), new("Q", rank.Left, rank.Top - 90, rank.Left + 12, rank.Top - 70)]))!;
        Assert.Equal("Rank I", Assert.Single(reading.Standings).Rank);
    }

    [Fact]
    public void Bars_that_make_no_sense_are_not_read()
    {
        Assert.Null(Read(Page("BOUNTY HUNTERS GUILD", "BOUNTY HUNTING", Hunter(0, 0.5, 0))));     // a gap
        Assert.Null(Read(Page("BOUNTY HUNTERS GUILD", "BOUNTY HUNTING", Hunter(0.4, 0.5, 0))));   // two begun
        Assert.Null(Read(Page("HEADHUNTERS", "STANDING", ("APPLICANT", 0), ("JR./CONTRACTOR", 0))));   // none
        // Four in a row, all lit, of a ladder that is not in the list: the one the player has may be below.
        Assert.Null(Read(Page("HEADHUNTERS", "ODD JOBS", ("ONE", 1), ("TWO", 1), ("THREE", 1), ("FOUR", 0.5))));
        // The last three cards were missed, so the ladder is not recognized.
        Assert.Null(Read(Page("BOUNTY HUNTERS GUILD", "BOUNTY HUNTING", Hunter(1, 1, 0.5)[..5])));
    }

    [Fact]
    public void The_highest_rank_has_none_after_it()
    {
        var standing = Assert.Single(Read(Page("WIKELO EMPORIUM", "BARTER & TRADE", ("NEW CUSTOMER", 1), ("VERY GOOD/CUSTOMER", 1), ("VERY BEST/CUSTOMER", 1)))!.Standings);
        Assert.Equal(("Very Best Customer", null, 1.0), (standing.Rank, standing.Next, standing.Progress));
    }

    [Theory]
    [InlineData(1920, 1080)]
    [InlineData(3440, 1440)]
    public void The_page_is_looked_for_around_the_middle_however_wide_the_window_is(int width, int height)
    {
        var (left, top, w, h) = ReputationScreen.Page.In(width, height);
        Assert.Equal(width / 2 - 0.25 * height, left, 1.0);
        Assert.Equal((0.91 * height, 0.15 * height, 0.65 * height), (w, top, h), (a, b) => Math.Abs(a.Item1 - b.Item1) < 2 && Math.Abs(a.Item2 - b.Item2) < 2 && Math.Abs(a.Item3 - b.Item3) < 2);
    }

    [Fact]
    public async Task It_reads_only_once_turned_on_and_keeps_the_ranks()
    {
        var page = Page("BOUNTY HUNTERS GUILD", "BOUNTY HUNTING", Hunter(1, 0.5, 0));
        using var picture = page.Picture;
        var settings = new OrbitOSSettings();
        var screen = new FakeScreen { Top = Tabs, Rest = page.Lines, Picture = picture };
        using var vm = FakeScreen.Dashboard(settings, screen, _ => true);
        vm.PumpScreen();
        Assert.True(vm.Reputation.CanTurnOn);
        Assert.Empty(screen.Asked);

        vm.SetReader(ScreenFeature.Reputation, true);
        for (var i = 0; i < 200 && vm.Reputation.IsEmpty; i++)
        {
            await Task.Delay(50, TestContext.Current.CancellationToken);
            vm.PumpScreen();
        }

        var faction = Assert.Single(vm.Reputation.Factions);
        Assert.StartsWith("50% to Guild Member · about 525 points", Assert.Single(faction.Standings).Next);
        Assert.Equal("Junior Guild Member", Assert.Single(settings.Reputation).Rank);
        // Only what belongs to the reader that is on.
        lock (screen.Asked) Assert.All(screen.Asked, a => Assert.Contains(a, new[] { ReputationScreen.Tabs, ReputationScreen.Page }));

        vm.SetReader(ScreenFeature.Reputation, false);
        Assert.Equal("", vm.Reputation.Status);
        Assert.Single(vm.Reputation.Factions);   // what was read stays until the player removes it
        vm.Reputation.RemoveCommand.Execute(vm.Reputation.Factions[0]);
        Assert.Empty(settings.Reputation);
    }

    [Fact]
    public void A_newer_read_replaces_that_ladder_only()
    {
        var settings = new OrbitOSSettings();
        using var vm = new StarCitizenViewModel(() => settings);
        var at = DateTimeOffset.UtcNow;
        vm.Reputation.Note(new("Headhunters", [new("Standing", "Applicant", 0.2, "Jr. Contractor", 0, 350), new("Ship Combat", "Rank I", 0.5, "Rank II", null, null)]), at);
        vm.Reputation.Note(new("Headhunters", [new("Standing", "Jr. Contractor", 0.1, "Contractor", 350, 750)]), at);
        Assert.Equal(["Rank I", "Jr. Contractor"], Assert.Single(vm.Reputation.Factions).Standings.Select(s => s.Rank));
    }
}
