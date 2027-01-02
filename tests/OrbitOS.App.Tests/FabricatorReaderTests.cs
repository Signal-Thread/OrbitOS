using Nexus.UI.Telemetry;
using OrbitOS.App.Services.Blueprints;
using OrbitOS.App.Settings;
using OrbitOS.App.ViewModels;
using SkiaSharp;

namespace OrbitOS.App.Tests;

/// <summary>Finding the selected blueprint in what was read off the fabricator's screen, and the opt-in around it.</summary>
public sealed class FabricatorReaderTests
{
    private static readonly ScreenLine Open = new("FABRICATION KIOSK /FABRICATE", 140, 51, 339, 77);

    // Lines as the text recognition returned them for real fabricator screens.
    private static readonly ScreenLine[] Propulsor =
    [
        new("40", 290, 1, 335, 21), new("TH-01 PROPULSOR", 113, 127, 270, 153), new("Fabrication Time:", 322, 128, 425, 147),
        new("Container #OMMODITY CARGO Ti®", 111, 146, 315, 173), new("10s", 320, 142, 353, 166), new("STATISTICS", 112, 174, 186, 197),
        new("Attribute", 117, 195, 166, 216), new("Base Stats", 239, 198, 290, 214),
    ];

    private static ScreenLine[] Arms(string name) =>
    [
        new(name, 39, 76, 345, 104), new("Armor →ARMS · Tier", 37, 97, 208, 126), new("1m 30s", 258, 94, 313, 116),
        new("STATISTICS", 39, 130, 119, 150), new("Attribute", 46, 152, 95, 171),
    ];

    private static string? Selected(params ScreenLine[] lines)
        => FabricatorScreen.Selected(lines, BlueprintCatalog.Default) is { Known: true } selected ? selected.Name : null;

    [Fact]
    public void The_selected_blueprint_is_found_above_its_statistics()
        => Assert.Equal("TH-01 Propulsor", Selected(Propulsor));

    [Theory]
    [InlineData("ORC-MKX ARMS WOODLANafting time")]
    [InlineData("ORC-MKX ARMS WOODLAN@rafting time")]
    [InlineData("ORC-MKX ARMS WOODLAND")]
    public void A_long_name_that_runs_into_the_next_label_is_still_found(string read)
        => Assert.Equal("ORC-mkX Arms Woodland", Selected(Arms(read)));

    [Fact]
    public void Nothing_is_found_when_none_is_selected_or_a_line_is_missing()
    {
        Assert.Null(Selected(new ScreenLine("SELECT A BLUEPRINT TO FABRICATE", 58, 271, 622, 320)));
        // Without the category line, the name would be taken for it.
        Assert.Null(Selected(Propulsor.Where(l => !l.Text.StartsWith("Container", StringComparison.Ordinal)).ToArray()));
        Assert.Null(Selected(Arms("SOMETHING NOT IN THE LIST")));
    }

    [Theory]
    [InlineData("FABRICATION KIOSK //FABRICATE", true)]
    [InlineData("FABR1CATION KI0SK", true)]
    [InlineData("FABRICATION", false)]
    [InlineData("CLEAR FILTERS", false)]
    public void The_fabricator_is_known_by_its_heading(string text, bool open)
        => Assert.Equal(open, FabricatorScreen.IsOpen([new(text, 0, 0, 10, 10)]));

    [Theory]
    [InlineData("KARNA RIFLE BATTERY (35 CAP)", "Karna Rifle Battery (35 cap)")]
    [InlineData("KARNA RIFIE", "Karna Rifle")]                  // a letter misread
    [InlineData("KARNA RIFLE BATTERY (36 CAP)", null)]          // a number misread: could be another one
    [InlineData("IND/2/B S00 HOFSTEDE", "S00 Hofstede")]
    [InlineData("SOO HOFSTEDE", "S00 Hofstede")]
    [InlineData("", null)]
    public void A_name_is_matched_only_when_it_is_certain(string read, string? expected)
        => Assert.Equal(expected, BlueprintCatalog.Default.Match(read));

    [Fact]
    public void Every_shipped_name_is_found_as_itself()
        => Assert.All(BlueprintCatalog.Default.Names, n => Assert.Equal(n, BlueprintCatalog.Default.Match(n.ToUpperInvariant())));

    private sealed class FakeScreen : IScreenReader
    {
        public ScreenLine[]? Heading { get; set; }
        public ScreenLine[]? Details { get; set; } = [];
        /// <summary>The smaller part of the details; the same lines unless set.</summary>
        public ScreenLine[]? Name { get; init; }
        public Exception? Problem { get; set; }
        public Action? OnRead { get; set; }
        public List<ScreenArea> Asked { get; } = [];
        public bool IsSupported { get; init; } = true;

        public IReadOnlyList<ScreenLine>? Read(ScreenArea area)
        {
            lock (Asked) Asked.Add(area);
            OnRead?.Invoke();
            if (Problem is not null) throw Problem;
            return area == FabricatorScreen.Heading ? Heading : area == FabricatorScreen.Name ? Name ?? Details : Details;
        }

        public void Dispose() { }
    }

    [Fact]
    public void The_details_are_read_only_while_the_fabricator_is_open()
    {
        var screen = new FakeScreen { Heading = [new("CONTRACTS", 0, 0, 10, 10)], Details = Propulsor };
        var watcher = new FabricatorWatcher(screen, BlueprintCatalog.Default);
        Assert.False(watcher.Look(Ct));
        screen.Heading = null;   // another window is in front
        Assert.False(watcher.Look(Ct));
        Assert.All(screen.Asked, a => Assert.Equal(FabricatorScreen.Heading, a));
    }

    [Fact]
    public void A_selected_blueprint_is_reported_once()
    {
        var screen = new FakeScreen { Heading = [Open], Details = Propulsor };
        var watcher = new FabricatorWatcher(screen, BlueprintCatalog.Default);
        Assert.True(watcher.Look(Ct));
        Assert.True(watcher.TryTake(out var selected));
        Assert.Equal(new("TH-01 Propulsor", true), selected);
        watcher.Look(Ct);
        Assert.False(watcher.TryTake(out _));

        screen.Details = Arms("ORC-MKX ARMS WOODLAND");
        watcher.Look(Ct);
        Assert.True(watcher.TryTake(out selected));
        Assert.Equal(new("ORC-mkX Arms Woodland", true), selected);
    }

    [Fact]
    public void What_is_read_only_once_is_not_reported()
    {
        // The screen changes between the two reads of each look: nothing was there for two in a row.
        string[] names = ["KARNA RIFLE", "PALATINO ARMS"];
        var (reads, screen) = (0, new FakeScreen { Heading = [Open] });
        screen.OnRead = () => screen.Details = Arms(names[reads++ % 2]);
        var watcher = new FabricatorWatcher(screen, BlueprintCatalog.Default);
        for (var i = 0; i < 5; i++) watcher.Look(Ct);
        Assert.False(watcher.TryTake(out _));
    }

    [Fact]
    public void Closing_the_fabricator_is_noticed()
    {
        var screen = new FakeScreen { Heading = [Open], Details = Propulsor };
        var watcher = new FabricatorWatcher(screen, BlueprintCatalog.Default);
        Assert.True(watcher.Look(Ct));
        (screen.Heading, screen.Details) = ([], []);
        watcher.Look(Ct);
        screen.Asked.Clear();
        Assert.False(watcher.Look(Ct));
        Assert.Equal([FabricatorScreen.Heading], screen.Asked);
    }

    [Fact]
    public void The_game_going_to_the_back_is_noticed_at_once()
    {
        var screen = new FakeScreen { Heading = [Open], Details = Propulsor };
        var watcher = new FabricatorWatcher(screen, BlueprintCatalog.Default);
        Assert.True(watcher.Look(Ct));
        (screen.Heading, screen.Details) = (null, null);
        Assert.False(watcher.Look(Ct));
    }

    [Fact]
    public void The_whole_panel_is_read_when_the_name_is_not_where_it_usually_is()
    {
        var screen = new FakeScreen { Heading = [Open], Details = Propulsor, Name = [] };
        var watcher = new FabricatorWatcher(screen, BlueprintCatalog.Default);
        watcher.Look(Ct);
        Assert.True(watcher.TryTake(out var selected));
        Assert.Equal("TH-01 Propulsor", selected.Name);
    }

    /// <summary>
    /// A game in which the player selects one blueprint after another. Reading takes as long as the shipped recognition did
    /// on a 1920 × 1080 screenshot, on one thread: 0.7 s for the heading, 1 s for the details, half that for their smaller part.
    /// </summary>
    private sealed class ClickedThrough(TimeSpan each, TimeSpan from, params string[] names) : IScreenReader
    {
        public TimeSpan Now { get; set; }
        public bool Done => Now > from + each * names.Length;
        public bool IsSupported => true;

        public IReadOnlyList<ScreenLine>? Read(ScreenArea area)
        {
            if (Now < from) return null;   // another window is in front
            var selected = Math.Min((int)((Now - from) / each), names.Length - 1);   // the picture is taken first, then read
            Now += TimeSpan.FromSeconds(area == FabricatorScreen.Heading ? 0.7 : area == FabricatorScreen.Details ? 1 : 0.5);
            return area == FabricatorScreen.Heading ? [Open] : Arms(names[selected].ToUpperInvariant());
        }

        public void Dispose() { }
    }

    private static List<string> Offered(ClickedThrough game)
    {
        var watcher = new FabricatorWatcher(game, BlueprintCatalog.Default);
        var offered = new List<string>();
        while (!game.Done)
        {
            watcher.Look(Ct);
            while (watcher.TryTake(out var selected)) offered.Add(selected.Name);
            game.Now += watcher.Pause;
        }
        return offered;
    }

    private static readonly string[] Clicked =
        ["Palatino Core Sunstone", "Antium Helmet Maroon", "Palatino Arms", "Karna Rifle", "S00 Hofstede", "TH-01 Propulsor", "Palatino Core"];

    [Fact]
    public void Each_of_several_blueprints_selected_for_two_seconds_is_reported()
        => Assert.Equal(Clicked, Offered(new ClickedThrough(TimeSpan.FromSeconds(2), TimeSpan.Zero, Clicked)));

    [Theory]
    [InlineData(1.0), InlineData(1.9), InlineData(2.6)]
    public void One_selected_right_after_the_player_comes_back_to_the_game_is_reported(double away)
        => Assert.Equal(Clicked[..1], Offered(new ClickedThrough(TimeSpan.FromSeconds(2.5), TimeSpan.FromSeconds(away), Clicked[0])));

    [Fact]
    public async Task A_failure_stops_it_and_is_shown()
    {
        using var watcher = new FabricatorWatcher(new FakeScreen { Problem = new InvalidOperationException("test") }, BlueprintCatalog.Default);
        Assert.Equal(FabricatorWatch.Off, watcher.State);
        watcher.Set(true);
        await Until(() => watcher.State == FabricatorWatch.Failed);
        watcher.Set(false);
        Assert.Equal(FabricatorWatch.Off, watcher.State);
    }

    [Fact]
    public async Task The_screen_is_not_looked_at_until_the_player_turns_it_on()
    {
        Assert.False(new OrbitOSSettings().WatchFabricatorScreen);
        var settings = new OrbitOSSettings();
        var screen = new FakeScreen { Heading = [Open], Details = Propulsor };
        var saves = 0;
        using var vm = Dashboard(settings, screen, _ => { saves++; return true; });
        vm.PumpBlueprints();
        Assert.True(vm.Blueprints.CanTurnOnReader);
        Assert.Equal("", vm.Blueprints.ReaderStatus);
        Assert.Empty(screen.Asked);

        vm.SetFabricatorReader(true);
        Assert.True(settings.WatchFabricatorScreen);
        Assert.Equal(1, saves);
        Assert.False(vm.Blueprints.CanTurnOnReader);
        await Until(() => { vm.PumpBlueprints(); return vm.Blueprints.HasSeen; });
        Assert.Equal("Reading the fabricator", vm.Blueprints.ReaderStatus);
        // It asks; it adds nothing by itself.
        Assert.Equal(["TH-01 Propulsor"], vm.Blueprints.Seen);
        Assert.Empty(settings.OwnedBlueprints);

        vm.Blueprints.AddOwnedCommand.Execute("TH-01 Propulsor");
        Assert.Equal("TH-01 Propulsor", Assert.Single(settings.OwnedBlueprints).Name);
        Assert.False(vm.Blueprints.HasSeen);

        vm.SetFabricatorReader(false);
        Assert.False(settings.WatchFabricatorScreen);
        Assert.Equal("", vm.Blueprints.ReaderStatus);
    }

    [Fact]
    public async Task The_card_asks_about_all_of_them_and_says_why_it_does_not_ask()
    {
        var settings = new OrbitOSSettings { WatchFabricatorScreen = true, OwnedBlueprints = [new() { Name = "Karna Rifle" }] };
        var screen = new FakeScreen { Heading = [Open] };
        using var vm = Dashboard(settings, screen, _ => true);
        var card = vm.Blueprints;
        async Task Select(string name, Func<bool> until)
        {
            screen.Details = Arms(name);
            await Until(() => { vm.PumpBlueprints(); return until(); });
        }

        await Select("PALATINO CORE SUNSTONE", () => card.Seen.Count == 1);
        await Select("ANTIUM HELMET MAROON", () => card.Seen.Count == 2);
        Assert.Equal(["Palatino Core Sunstone", "Antium Helmet Maroon"], card.Seen);
        Assert.Equal("", card.ReaderNote);

        await Select("KARNA RIFLE", () => card.ReaderNote.Length > 0);
        Assert.Equal("Selected at the fabricator: Karna Rifle. It is already on your Owned list.", card.ReaderNote);

        await Select("NEW THING MK9", () => card.ReaderNote.Contains("NEW THING MK9"));
        Assert.Equal("The name selected at the fabricator reads “NEW THING MK9”, and OrbitOS knows no such blueprint. If you have it, add it under Owned.", card.ReaderNote);

        screen.Details = Propulsor.Where(l => !l.Text.StartsWith("Container", StringComparison.Ordinal)).ToArray();
        await Until(() => { vm.PumpBlueprints(); return card.ReaderNote.Contains("could not be read"); });

        card.DismissSeenCommand.Execute("Antium Helmet Maroon");
        await Select("ANTIUM HELMET MAROON", () => card.ReaderNote.Contains("you don't have it"));
        Assert.Equal(["Palatino Core Sunstone"], card.Seen);

        await Select("PALATINO CORE SUNSTONE", () => card.ReaderNote.Length == 0);   // still asked about
        await Select("KARNA RIFLE", () => card.ReaderNote.Length > 0);
        vm.SetFabricatorReader(false);
        Assert.Equal("", card.ReaderNote);
    }

    // The dashboard with its changes going through the real transaction, as in the app.
    private static StarCitizenViewModel Dashboard(OrbitOSSettings settings, FakeScreen screen, Func<OrbitOSSettings, bool> trySave)
    {
        StarCitizenViewModel? vm = null;
        var effects = new StopOnOptOut(() => vm!.StopWhatWasTurnedOff());
        var coordinator = new SettingsCoordinator(settings, trySave, effects, new UsageStats(() => false));
        return vm = new StarCitizenViewModel(() => settings,
            changeSettings: edit => coordinator.TryApply(edit, countToggles: false))
        { Fabricator = new(screen, BlueprintCatalog.Default) };
    }

    private sealed class StopOnOptOut(Action stop) : ISettingsEffects
    {
        public void ReportingChanged() { }
        public void GameSourceChanged() { }
        public void DiscordChanged() { }
        public void VoiceChanged() { }
        public void OverlayChanged() { }
        public void ReplaysTurnedOff() { }
        public void KeybindBackupChanged() { }
        public void OptedOut() => stop();
    }

    [Fact]
    public void Turning_it_on_does_nothing_when_that_cannot_be_saved()
    {
        var settings = new OrbitOSSettings();
        var screen = new FakeScreen { Heading = [Open], Details = Propulsor };
        using var vm = Dashboard(settings, screen, _ => false);

        vm.SetFabricatorReader(true);

        Assert.False(settings.WatchFabricatorScreen);
        Assert.Equal(FabricatorWatch.Off, vm.Fabricator.State);
        Assert.Empty(screen.Asked);
        Assert.True(vm.Blueprints.CanTurnOnReader);
        Assert.Contains("not saved", vm.Blueprints.ReaderProblem);
    }

    [Fact]
    public async Task Turning_it_off_stops_it_before_the_write_and_even_when_that_fails()
    {
        var settings = new OrbitOSSettings { WatchFabricatorScreen = true };
        var screen = new FakeScreen { Heading = [Open], Details = Propulsor };
        FabricatorWatch? whileWriting = null;
        StarCitizenViewModel? vm = null;
        using var dashboard = vm = Dashboard(settings, screen, _ => { whileWriting = vm!.Fabricator.State; return false; });
        await Until(() => { vm.PumpBlueprints(); return vm.Blueprints.HasSeen; });

        vm.SetFabricatorReader(false);

        Assert.Equal(FabricatorWatch.Off, whileWriting);
        Assert.False(settings.WatchFabricatorScreen);
        Assert.False(vm.Blueprints.HasSeen);
        Assert.Contains("not saved", vm.Blueprints.ReaderProblem);
        vm.PumpBlueprints();
        Assert.Equal(FabricatorWatch.Off, vm.Fabricator.State);
    }

    [Fact]
    public void The_details_are_not_read_once_it_was_turned_off()
    {
        using var off = new CancellationTokenSource();
        var screen = new FakeScreen { Heading = [Open], Details = Propulsor, OnRead = off.Cancel };
        new FabricatorWatcher(screen, BlueprintCatalog.Default).Look(off.Token);
        Assert.Equal([FabricatorScreen.Heading], screen.Asked);
    }

    [Fact]
    public async Task Turned_on_again_it_looks_for_the_heading_first()
    {
        var screen = new FakeScreen { Heading = [Open], Details = Propulsor };
        using var watcher = new FabricatorWatcher(screen, BlueprintCatalog.Default);
        watcher.Set(true);
        var seen = false;
        await Until(() => seen |= watcher.TryTake(out _));
        watcher.Set(false);
        screen.OnRead = () => throw new InvalidOperationException("test");   // ends it at the first read
        await Task.Delay(50, Ct);
        lock (screen.Asked) screen.Asked.Clear();
        watcher.Set(true);
        await Until(() => watcher.State == FabricatorWatch.Failed);
        Assert.Equal([FabricatorScreen.Heading], screen.Asked);
    }

    [Fact]
    public void It_is_not_offered_where_it_cannot_work()
    {
        var settings = new OrbitOSSettings { WatchFabricatorScreen = true };
        using var vm = new StarCitizenViewModel(() => settings) { Fabricator = new(new FakeScreen { IsSupported = false }, BlueprintCatalog.Default) };
        vm.PumpBlueprints();
        Assert.False(vm.Blueprints.CanTurnOnReader);
        Assert.Equal("", vm.Blueprints.ReaderStatus);
    }

    /// <summary>
    /// The picture is a file because text drawn here would depend on the PC: with no usable default font, Skia draws nothing.
    /// It is not from the game: white "FABRICATION KIOSK" at (60, 120) on black, 900 × 300, drawn with SkiaSharp in
    /// 44 px Barlow Semi Condensed Medium (OFL 1.1, from Nexus.UI).
    /// </summary>
    [Fact]
    public void The_shipped_text_recognition_reads_a_picture()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "synthetic-heading.png");
        using var picture = SKBitmap.Decode(path);
        Assert.True(picture is not null, $"Could not decode {path}");
        using var recognizer = new TextRecognizer();
        var lines = recognizer.Read(picture);
        Assert.True(FabricatorScreen.IsOpen(lines),
            lines.Count == 0 ? "No text was found in the picture" : $"Read instead: {string.Join(" | ", lines.Select(l => l.Text))}");
    }

    [Fact]
    public void Windows_copies_a_part_of_the_screen()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        if (!OperatingSystem.IsWindows()) return;
        using var picture = WindowsScreenReader.Copy(0, 0, 120, 60);
        Assert.Equal((120, 60), (picture.Width, picture.Height));
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 200 && !done(); i++) await Task.Delay(50, Ct);
        Assert.True(done());
    }
}
