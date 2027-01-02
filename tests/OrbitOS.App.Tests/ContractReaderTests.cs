using OrbitOS.App.Services.Contracts;
using OrbitOS.App.Services.ScreenReading;
using OrbitOS.App.Settings;
using OrbitOS.App.ViewModels;
using SignalThread.Orbit.GameLog;

namespace OrbitOS.App.Tests;

/// <summary>Reading the selected contract off the mobiGlas contracts page. The lines are where they are on a 1080p screen of 5.0.</summary>
public sealed class ContractReaderTests
{
    private const int Height = 734;   // of the part that is read

    /// <summary>Text at this place, in window heights from the top left of the part.</summary>
    private static ScreenLine At(string text, double x, double middle, double height = 0.024)
        => new(text, x * 1080, (middle - height / 2) * 1080, (x + 0.007 * text.Length) * 1080, (middle + height / 2) * 1080);

    private static readonly ScreenLine[] Box =
    [
        At("Reward", 0.618, 0.031), At("88,000", 0.956, 0.031), At("Contract Availability", 0.615, 0.052), At("N/A", 0.991, 0.053),
        At("Contracted By", 0.618, 0.075), At("Covalex Independent Contractors", 0.783, 0.076), At("DETAILS", 0.035, 0.143, 0.029),
        At("You'll be grabbing cargo to deliver to different addresses.", 0.037, 0.21),
    ];

    private static readonly ScreenLine[] Hauling =
    [
        .. Box, At("Intra-System", 0.033, 0.020), At("Medium Multi-Delivery Supply Run", 0.032, 0.052, 0.045), At("PRIMARY OBJECTIVES", 0.549, 0.144, 0.026),
        At("Deliver Construction Materials to Everus", 0.53, 0.20), At("Harbor.", 0.53, 0.216), At("Collect Construction Materials from Levski.", 0.56, 0.24),
        At("Deliver Iron to Covalex Complex", 0.53, 0.27), At("Deliver Tin to Covalex Complex.", 0.53, 0.30), At("ACCEPT OFFER", 0.926, 0.645, 0.026),
    ];

    [Fact]
    public void The_selected_contract_is_read()
    {
        var read = ContractScreen.Read(Hauling, Height)!;
        Assert.Equal(("Medium Multi-Delivery Supply Run", true, 88_000, "Covalex Independent Contractors", (TimeSpan?)null), (read.Title, read.IsOffer, read.Reward, read.Giver, read.Left));
        Assert.Equal(["Everus Harbor", "Covalex Complex"], read.DropOffs);
    }

    [Fact]
    public void A_long_title_and_one_in_capitals_are_read()
    {
        Assert.Equal("Extra Small Covalex Shipment Needs Recovering",
            ContractScreen.Read([.. Box, At("Recovering", 0.032, 0.085, 0.046), At("Extra Small Covalex Shipment Needs", 0.033, 0.052, 0.043)], Height)!.Title);
        Assert.Equal("UWC'S HIRING REFUELERS", ContractScreen.Read([.. Box, At("UWC'S HIRING REFUELERS", 0.034, 0.051, 0.035)], Height)!.Title);
    }

    [Fact]
    public void Without_a_title_or_a_reward_nothing_is_read()
    {
        Assert.Null(ContractScreen.Read(Box, Height));
        Assert.Null(ContractScreen.Read([At("Please select a contract.", 0.45, 0.33)], Height));
    }

    [Theory]
    [InlineData("88,000", 88_000)]
    [InlineData("¤ 88,000", 88_000)]
    [InlineData("88,0O0", null)]
    [InlineData("88,0O5", null)]
    [InlineData("l5,000", null)]
    [InlineData("881000", null)]   // the comma, read as a digit
    public void Only_a_whole_reward_is_read(string text, int? reward)
        => Assert.Equal(reward, ContractScreen.Read(Hauling.Select(l => l.Text == "88,000" ? l with { Text = text } : l).ToArray(), Height)?.Reward);

    /// <summary>The offer with a deadline of these texts, side by side.</summary>
    private static ContractReading? WithDeadline(params string[] texts) => ContractScreen.Read(
        [.. Hauling, At("Contract Deadline", 0.618, 0.098), .. texts.Select((t, i) => At(t, 0.95 + 0.03 * i, 0.098))], Height);

    [Fact]
    public void A_value_that_is_read_in_pieces_is_read_whole_or_not_at_all()
    {
        Assert.Null(ContractScreen.Read([.. Hauling, At("1", 0.94, 0.031)], Height));   // 188,000
        Assert.Equal(new TimeSpan(1, 19, 0), WithDeadline("1h", "19m")!.Left);
        Assert.Null(WithDeadline("lh", "19m")!.Left);
    }

    [Fact]
    public void A_deadline_counts_only_when_two_looks_agree_on_it()
    {
        var page = new ContractPage();
        var screen = new FakeScreen { Top = [At("OFFERS", 0, 0.02), At("BEACONS", 0.4, 0.02)], Picture = new(1166, Height) };
        foreach (var time in new[] { "14h 53m", "11h 53m" })
        {
            screen.Rest = [.. Hauling, At("Contract Deadline", 0.618, 0.098), At(time, 0.95, 0.098)];
            page.Look(screen, CancellationToken.None);
        }
        Assert.False(page.TryTake(out _));
        page.Look(screen, CancellationToken.None);
        Assert.True(page.TryTake(out var read));
        Assert.Equal(new TimeSpan(11, 53, 0), read.Left);
    }

    [Theory]
    [InlineData("Defend InterSec Operative", "Defend Intersec Operative", true)]
    [InlineData("Medium Multi-Delivery Supply Run", "Medium Multi-Dellvery Supply Run", true)]
    [InlineData("Claim #98745: Aegis Gladius", "Claim #98746: Aegis Gladius", false)]
    [InlineData("Ship in Distress", "Minor Mining Job", false)]
    public void Titles_match_with_a_letter_misread_but_not_a_number(string read, string title, bool same)
        => Assert.Equal(same, ContractScreen.IsSameTitle(read, title));

    private static ContractReading Offer(string title, int reward) => new(title, true, reward, "Covalex", null, ["Everus Harbor"]);

    [Fact]
    public void The_card_shows_the_offer_that_was_accepted()
    {
        var now = new DateTimeOffset(2027, 1, 2, 12, 0, 0, TimeSpan.Zero);
        using var vm = new StarCitizenViewModel(() => new OrbitOSSettings()) { Screen = new(new FakeScreen()), Clock = () => now };
        vm.NoteContract(Offer("Supply Run", 88_000));
        vm.NoteContract(Offer("Ship in Distress", 58_000));
        vm.ApplyLogEvent(new ContractUpdated(now.AddSeconds(5), ContractChange.Accepted, "Supply Run", "a"));
        // Another offer with the same title, looked at later, is not the one the player has.
        now = now.AddMinutes(1);
        vm.NoteContract(Offer("Supply Run", 20_000));
        vm.ShowSession();
        Assert.Contains("   88,000 aUEC · Covalex", vm.ContractLines);
        Assert.Contains("   Deliver to Everus Harbor", vm.ContractLines);
        Assert.Equal(3, vm.ContractLines.Count);

        // Its own page says how much time is left.
        vm.NoteContract(new("Supply Run", false, 88_000, "Covalex", TimeSpan.Zero, []));
        vm.ShowSession();
        Assert.Contains("   88,000 aUEC · Covalex · out of time", vm.ContractLines);

        // One that pays something else is another contract, or misread: there is no telling which is right.
        vm.NoteContract(new("Supply Run", false, 20_000, "Covalex", null, []));
        vm.ShowSession();
        Assert.Single(vm.ContractLines);
    }

    [Theory]
    [InlineData(10, 2)]     // looked at just before accepting it; the other is the next one in the list
    [InlineData(3600, 1)]   // that was another one, an hour ago, and so can be the one read after it
    public void Of_offers_with_one_title_only_the_one_looked_at_when_accepting_counts(int secondsBefore, int lines)
    {
        var accepted = new DateTimeOffset(2027, 1, 2, 12, 0, 0, TimeSpan.Zero);
        var now = accepted.AddSeconds(-secondsBefore);
        using var vm = new StarCitizenViewModel(() => new OrbitOSSettings()) { Screen = new(new FakeScreen()), Clock = () => now };
        vm.NoteContract(Offer("Supply Run", 88_000) with { Left = TimeSpan.FromMinutes(10) });
        vm.ApplyLogEvent(new ContractUpdated(accepted, ContractChange.Accepted, "Supply Run", "a"));
        now = accepted.AddSeconds(5);
        vm.NoteContract(Offer("Supply Run", 20_000) with { Left = TimeSpan.FromMinutes(10) });
        now = accepted;
        vm.ShowSession();
        Assert.Equal(lines > 1 ? ["   88,000 aUEC · Covalex · 10 min left", "   Deliver to Everus Harbor"] : [], vm.ContractLines.Skip(1));   // counted from accepting it
    }

    [Fact]
    public void An_offer_that_was_accepted_is_not_taken_for_the_next_one_with_its_title()
    {
        var now = new DateTimeOffset(2027, 1, 2, 12, 0, 0, TimeSpan.Zero);
        using var vm = new StarCitizenViewModel(() => new OrbitOSSettings()) { Screen = new(new FakeScreen()), Clock = () => now };
        vm.NoteContract(Offer("Supply Run", 88_000));
        vm.ApplyLogEvent(new ContractUpdated(now.AddSeconds(5), ContractChange.Accepted, "Supply Run", "a"));
        vm.ApplyLogEvent(new ContractUpdated(now.AddSeconds(9), ContractChange.Accepted, "Supply Run", "b"));   // too quick to be read
        now = now.AddMinutes(1);
        vm.ShowSession();
        Assert.Single(vm.ContractLines);
    }

    [Theory]
    [InlineData("Shipment Recovery Tier I", "Shipment Recovery Tier II", "Shipment Recovery Tier I", 1)]
    [InlineData("Shipment Recovery Tier I", "Shipment Recovery Tier II", "Shipment Recovery Tier IT", 0)]   // either of them
    [InlineData("Shipment Recovery", "SHIPMENT RECOVERY", "Shipment Recovery", 0)]
    [InlineData("Shipment Recovery Tier I", "Ship in Distress", "Shipment Recovery Tier l", 1)]
    public void A_page_says_what_one_contract_pays_when_titles_are_alike(string title, string other, string read, int shown)
    {
        var now = new DateTimeOffset(2027, 1, 2, 12, 0, 0, TimeSpan.Zero);
        using var vm = new StarCitizenViewModel(() => new OrbitOSSettings()) { Screen = new(new FakeScreen()), Clock = () => now };
        vm.ApplyLogEvent(new ContractUpdated(now.AddMinutes(-2), ContractChange.Accepted, title, "a"));
        vm.ApplyLogEvent(new ContractUpdated(now.AddMinutes(-1), ContractChange.Accepted, other, "b"));
        vm.NoteContract(new(read, false, 88_000, "Covalex", null, []));
        vm.ShowSession();
        Assert.Equal(shown, vm.ContractLines.Count(l => l.Contains("88,000", StringComparison.Ordinal)));
        if (shown > 0) Assert.Contains("88,000", vm.ContractLines[1], StringComparison.Ordinal);

        // Still not the other one's once the one it was about is done.
        vm.ApplyLogEvent(new ContractUpdated(now, ContractChange.Completed, title, "a"));
        vm.ShowSession();
        Assert.Single(vm.ContractLines);
    }

    [Fact]
    public void An_offer_with_the_very_title_counts_before_one_that_is_alike()
    {
        var now = new DateTimeOffset(2027, 1, 2, 12, 0, 0, TimeSpan.Zero);
        using var vm = new StarCitizenViewModel(() => new OrbitOSSettings()) { Screen = new(new FakeScreen()), Clock = () => now };
        vm.NoteContract(Offer("Shipment Recovery Tier I", 88_000));
        vm.NoteContract(Offer("Shipment Recovery Tier II", 20_000));
        vm.ApplyLogEvent(new ContractUpdated(now.AddSeconds(5), ContractChange.Accepted, "Shipment Recovery Tier I", "a"));
        vm.ShowSession();
        Assert.Contains("   88,000 aUEC · Covalex", vm.ContractLines);
    }

    [Fact]
    public void An_offer_that_is_looked_at_for_long_still_counts()
    {
        var now = new DateTimeOffset(2027, 1, 2, 12, 0, 0, TimeSpan.Zero);
        using var vm = new StarCitizenViewModel(() => new OrbitOSSettings()) { Screen = new(new FakeScreen()), Clock = () => now };
        var screen = new FakeScreen { Top = [At("OFFERS", 0, 0.02), At("BEACONS", 0.4, 0.02)], Rest = Hauling, Picture = new(1166, Height) };
        foreach (var minutes in new[] { 0, 0, 5 })
        {
            now = now.AddMinutes(minutes);
            vm.Screen.Contract.Look(screen, CancellationToken.None);
            vm.PumpScreen();
        }
        vm.ApplyLogEvent(new ContractUpdated(now.AddSeconds(5), ContractChange.Accepted, "Medium Multi-Delivery Supply Run", "a"));
        vm.ShowSession();
        Assert.Contains("   88,000 aUEC · Covalex Independent Contractors", vm.ContractLines);
    }

    [Fact]
    public void The_page_is_read_only_while_its_tabs_are_there()
    {
        var page = new ContractPage();
        var screen = new FakeScreen { Top = [At("CAREER", 0, 0.02)], Rest = Hauling, Picture = new(1166, Height) };
        Assert.False(page.Look(screen, CancellationToken.None));
        Assert.Equal([ContractScreen.Tabs], screen.Asked);
        screen.Top = [At("OFFERS", 0, 0.02), At("ACCEPTED (0/10)", 0.1, 0.02), At("BEACONS", 0.4, 0.02)];
        Assert.True(page.Look(screen, CancellationToken.None));
        Assert.False(page.TryTake(out _));
        page.Look(screen, CancellationToken.None);
        Assert.True(page.TryTake(out var read));
        Assert.Equal(88_000, read.Reward);
        page.Look(screen, CancellationToken.None);
        Assert.False(page.TryTake(out _));
    }
}
