using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.VisualTree;
using Nexus.UI.Controls;
using OrbitOS.App.Settings;
using OrbitOS.App.ViewModels;
using OrbitOS.App.Views;

namespace OrbitOS.App.Tests;

/// <summary>The main window laid out for real on sample data: its sizes, its keyboard use and its saved layout.</summary>
[Collection(HeadlessUiCollection.Name)]
public sealed class DashboardUiTests(HeadlessUi ui)
{
    private const RawInputModifiers MoveKeys = RawInputModifiers.Control | RawInputModifiers.Shift;

    /// <summary>A phone-like sliver, the window's own minimum, Steam Deck, and a desktop.</summary>
    public static TheoryData<double, double, int> Sizes => new() { { 400, 720, 1 }, { 720, 480, 1 }, { 1280, 800, 2 }, { 1920, 1080, 4 } };

    [Theory, MemberData(nameof(Sizes))]
    public Task Every_tab_and_card_fits_the_window_and_every_control_has_a_name(double width, double height, int columns) => ui.Run(() =>
    {
        using var app = new UiApp();
        var window = Open(app, width, height);
        Assert.True(Panel(window).DropTargetAt(new Point(width, 0)).Column == columns - 1);

        for (var tab = 1; tab <= app.Dashboard.WorkspaceTabs.Tabs.Count; tab++)
        {
            app.Main.SelectTabByIndexCommand.Execute($"{tab}");
            UiWindowExtensions.Settle();
            Assert.Equal(app.Dashboard.Cards.Count(c => c.IsShown), window.Shown<CardFrame>().Count(f => f.Classes.Contains("card")));
            AssertTabStripFits(window);
            Assert.All(window.Shown<CardFrame>(), card => AssertInWidth(card, window));
            foreach (var control in Panel(window).Shown<Control>().Where(IsOperated))
            {
                AssertInWidth(control, window);
                Assert.True(control.SpokenName().Count(char.IsLetter) > 1, $"{Card(control)?.Id}: {control} is read out as \"{control.SpokenName()}\"");
            }
        }
        window.Close();
    });

    [Fact]
    public Task Long_names_do_not_push_anything_out_of_a_narrow_window() => ui.Run(() =>
    {
        using var app = new UiApp();
        var window = Open(app, 400, 720);
        var tabs = app.Dashboard.WorkspaceTabs;
        foreach (var tab in tabs.Tabs.ToList()) tabs.Rename(tab.Id, new string('W', 40));
        var words = string.Concat(Enumerable.Repeat("Drake Cutlass Black Best In Show ", 6));
        app.Dashboard.ShipName = app.Dashboard.ShipMaker = app.Dashboard.Location = app.Dashboard.QuantumTarget = words;
        app.Dashboard.Handle = new string('W', 60);
        foreach (var card in app.Dashboard.Cards.Take(4)) card.IsCollapsed = true;
        UiWindowExtensions.Settle();

        AssertTabStripFits(window);
        foreach (var card in window.Shown<CardFrame>())
        {
            AssertInWidth(card, window);
            Assert.All(card.Shown<Button>(), b => AssertInWidth(b, window));
        }
        window.Close();
    });

    [Fact]
    public Task Card_buttons_say_which_card_and_what_they_will_do() => ui.Run(() =>
    {
        using var app = new UiApp();
        var window = Open(app, 1280, 800);

        Assert.Equal(["Move VITALS", "Make VITALS two columns wide", "Collapse VITALS"], HeaderButtons(window, "sc.vitals").Select(b => b.SpokenName()));
        Assert.All(HeaderButtons(window, "sc.vitals"), b => Assert.False(string.IsNullOrEmpty(ToolTip.GetTip(b) as string)));

        app.Dashboard.Cards.Single(c => c.Id == "sc.vitals").ToggleWidthCommand.Execute(null);
        app.Dashboard.Cards.Single(c => c.Id == "sc.vitals").ToggleCollapseCommand.Execute(null);
        UiWindowExtensions.Settle();
        Assert.Equal(["Move VITALS", "Make VITALS one column wide", "Expand VITALS"], HeaderButtons(window, "sc.vitals").Select(b => b.SpokenName()));
        window.Close();
    });

    [Fact]
    public Task A_card_is_collapsed_and_widened_with_the_keyboard_and_keeps_the_focus() => ui.Run(() =>
    {
        using var app = new UiApp();
        var window = Open(app, 1280, 800);
        var vitals = app.Dashboard.Cards.Single(c => c.Id == "sc.vitals");
        var buttons = HeaderButtons(window, "sc.vitals");

        buttons[0].Focus(NavigationMethod.Tab);
        window.Press(PhysicalKey.Tab);
        window.Press(PhysicalKey.Space);
        Assert.True(vitals.IsWide);
        Assert.Same(buttons[1], window.Focused());

        window.Press(PhysicalKey.Tab);
        window.Press(PhysicalKey.Enter);
        Assert.True(vitals.IsCollapsed);
        Assert.Same(buttons[2], window.Focused());
        Assert.Contains(":focus-visible", buttons[2].Classes); // what draws the focus ring
        window.Close();
    });

    [Fact]
    public Task Ctrl_Shift_arrows_move_a_card_and_the_focus_goes_with_it() => ui.Run(() =>
    {
        using var app = new UiApp();
        var window = Open(app, 1280, 800);
        var start = Place(window, "sc.flight");
        Assert.Equal(0, start.Column);
        HeaderButtons(window, "sc.flight")[2].Focus(NavigationMethod.Tab);

        window.Press(PhysicalKey.ArrowRight, MoveKeys);
        Assert.Equal(1, Place(window, "sc.flight").Column);
        AssertFocusOn(window, "sc.flight", 2);

        window.Press(PhysicalKey.ArrowRight, MoveKeys); // already in the last column
        Assert.Equal(1, Place(window, "sc.flight").Column);

        var before = Place(window, "sc.flight").Row;
        window.Press(PhysicalKey.ArrowDown, MoveKeys);
        Assert.Equal(before + 1, Place(window, "sc.flight").Row);
        AssertFocusOn(window, "sc.flight", 2);

        window.Press(PhysicalKey.ArrowUp, MoveKeys);
        window.Press(PhysicalKey.ArrowLeft, MoveKeys);
        Assert.Equal(0, Place(window, "sc.flight").Column);
        AssertFocusOn(window, "sc.flight", 2);

        // Saved like a drag.
        var saved = app.Boot.Store.Peek().Dashboard.Workspaces[0].Cards;
        Assert.Equal(app.Dashboard.Cards.Select(c => c.Id), saved.OrderBy(c => c.Order).Select(c => c.Id));
        Assert.Equal(0, saved.Single(c => c.Id == "sc.flight").Column);
        window.Close();
    });

    [Fact]
    public Task The_move_menu_offers_only_the_ways_the_card_can_go() => ui.Run(() =>
    {
        using var app = new UiApp();
        var window = Open(app, 1280, 800);
        var move = HeaderButtons(window, "sc.pilot")[0];
        move.Focus(NavigationMethod.Tab);

        window.Press(PhysicalKey.Enter);
        var items = Assert.IsType<MenuFlyout>(move.Flyout).Items.OfType<MenuItem>().ToList();
        Assert.True(move.Flyout.IsOpen);
        Assert.Equal([("Move up", false), ("Move down", true), ("Move left", false), ("Move right", true)],
            items.Select(i => ((string)i.Header!, i.IsEnabled)));

        items[1].RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        move.Flyout.Hide();
        UiWindowExtensions.Settle();
        Assert.Equal((0, 1), Place(window, "sc.pilot"));
        AssertFocusOn(window, "sc.pilot", 0);
        window.Close();
    });

    [Fact]
    public Task Moving_in_a_one_column_window_keeps_the_columns_chosen_on_a_wide_one() => ui.Run(() =>
    {
        using var app = new UiApp(s => s.Dashboard = new()
        {
            ActiveWorkspaceId = "own",
            Workspaces = [new() { Id = "own", Name = "Own", Cards =
            [
                new() { Id = "sc.pilot", Order = 0, Column = 1 }, new() { Id = "sc.vitals", Order = 1 }, new() { Id = "sc.flight", Order = 2, Column = 0 },
            ] }],
        });
        var window = Open(app, 400, 720);
        HeaderButtons(window, "sc.vitals")[0].Focus(NavigationMethod.Tab);

        window.Press(PhysicalKey.ArrowUp, MoveKeys);
        Assert.Equal((0, 0), Place(window, "sc.vitals"));
        window.Press(PhysicalKey.ArrowDown, MoveKeys);
        window.Press(PhysicalKey.ArrowDown, MoveKeys);

        Assert.Equal(["sc.pilot", "sc.flight", "sc.vitals"], app.Dashboard.Cards.Take(3).Select(c => c.Id));
        Assert.Equal([1, 0, -1], app.Dashboard.Cards.Take(3).Select(c => c.Column));
        window.Close();
    });

    [Fact]
    public Task The_move_keys_leave_a_text_box_alone() => ui.Run(() =>
    {
        using var app = new UiApp();
        var window = Open(app, 1280, 800);
        app.Dashboard.SelectTabCommand.Execute(StarCitizenViewModel.MiningTab);
        UiWindowExtensions.Settle();
        var order = app.Dashboard.Cards.Select(c => c.Id).ToList();
        Panel(window).Shown<TextBox>().First().Focus(NavigationMethod.Tab);

        window.Press(PhysicalKey.ArrowDown, MoveKeys);

        Assert.Equal(order, app.Dashboard.Cards.Select(c => c.Id));
        window.Close();
    });

    [Fact]
    public Task Dropping_a_dragged_card_still_moves_it() => ui.Run(() =>
    {
        using var app = new UiApp();
        var window = Open(app, 1280, 800);
        var target = Container(window, "sc.vitals").BoundsIn(window).TopLeft + new Point(100, 20);
        var data = new DataTransfer();
        data.Add(DataTransferItem.Create(StarCitizenDashboard.CardFormat, "sc.pilot"));

        window.DragDrop(target, RawDragEventType.DragEnter, data, DragDropEffects.Move);
        window.DragDrop(target, RawDragEventType.DragOver, data, DragDropEffects.Move);
        Assert.True(window.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "ScDropLine").IsVisible);
        window.DragDrop(target, RawDragEventType.Drop, data, DragDropEffects.Move);
        UiWindowExtensions.Settle();

        Assert.Equal((1, 0), Place(window, "sc.pilot"));
        Assert.Equal((1, 1), Place(window, "sc.vitals"));
        window.Close();
    });

    [Fact]
    public Task The_tab_strip_is_walked_in_reading_order_and_ends_at_the_add_button() => ui.Run(() =>
    {
        using var app = new UiApp();
        var window = Open(app, 720, 480);
        var strip = window.Shown<Button>().Where(b => b.Classes.Contains("tab")).ToList();
        strip.Single(b => b.SpokenName().StartsWith("Overview", StringComparison.Ordinal)).Focus(NavigationMethod.Tab);

        var walked = new List<string> { window.Focused()!.SpokenName() };
        while (walked.Count < strip.Count)
        {
            window.Press(PhysicalKey.Tab);
            walked.Add(window.Focused()!.SpokenName());
        }

        Assert.Equal([.. app.Dashboard.WorkspaceTabs.Tabs.Select(t => t.AccessibleName), "Add a workspace"], walked);
        window.Close();
    });

    /// <summary>As a build from before workspaces saved it, and as one from before the move buttons did.</summary>
    [Theory]
    [InlineData("""{ "Dashboard": { "Cards": [CARDS] } }""")]
    [InlineData("""{ "Dashboard": { "Cards": [], "Workspaces": [{ "Id": "own", "Name": "Own", "Cards": [CARDS] }], "ActiveWorkspaceId": "own" } }""")]
    public Task An_old_saved_layout_is_shown_as_it_was_and_saved_in_the_same_shape(string json) => ui.Run(() =>
    {
        const string cards = """
            { "Id": "sc.flight", "Order": 0, "Column": 1, "Visible": true, "Width": 452, "Collapsed": false },
            { "Id": "sc.pilot", "Order": 1, "Column": 0, "Visible": true, "Width": 452, "Collapsed": true },
            { "Id": "sc.vitals", "Order": 2, "Column": 0, "Visible": true, "Width": 452, "Collapsed": false },
            { "Id": "sc.party", "Order": 3, "Column": 0, "Visible": false, "Width": 452, "Collapsed": false },
            { "Id": "sc.gone", "Order": 4, "Column": 0, "Visible": true, "Width": 452, "Collapsed": false }
            """;
        var old = Directory.CreateTempSubdirectory("orbitos-old-");
        try
        {
            var file = Path.Combine(old.FullName, "settings.json");
            File.WriteAllText(file, json.Replace("CARDS", cards, StringComparison.Ordinal));
            var dashboard = new OrbitOSSettingsStore(file).Peek().Dashboard;

            using var app = new UiApp(s => s.Dashboard = dashboard);
            var window = Open(app, 1280, 800);
            Assert.Equal((1, 0), Place(window, "sc.flight"));
            Assert.Equal((0, 0), Place(window, "sc.pilot"));
            Assert.Equal((0, 1), Place(window, "sc.vitals"));
            Assert.True(app.Dashboard.Cards.Single(c => c.Id == "sc.pilot").IsCollapsed);
            Assert.False(Container(window, "sc.party").IsVisible);

            HeaderButtons(window, "sc.vitals")[0].Focus(NavigationMethod.Tab);
            window.Press(PhysicalKey.ArrowUp, MoveKeys);
            Assert.Equal((0, 0), Place(window, "sc.vitals"));

            var saved = JsonNode.Parse(File.ReadAllText(app.Boot.Store.Path))!["Dashboard"]!["Workspaces"]![0]!["Cards"]![0]!.AsObject();
            Assert.Equal(["Id", "Order", "Column", "Visible", "Width", "Collapsed"], saved.Select(p => p.Key));
            window.Close();
        }
        finally
        {
            old.Delete(recursive: true);
        }
    });

    [Fact]
    public Task Every_blueprint_seen_at_the_fabricator_is_asked_about_at_once() => ui.Run(() =>
    {
        using var app = new UiApp();
        var window = Open(app, 1280, 800);
        var blueprints = app.Dashboard.Blueprints;
        foreach (var name in blueprints.Seen.ToList()) blueprints.DismissSeenCommand.Execute(name);

        // One after the other, none answered, as when the player clicks through the list.
        string[] names = ["Palatino Core Sunstone", "Antium Helmet Maroon", "Palatino Arms", "Karna Rifle Battery (35 cap)"];
        foreach (var name in names)
        {
            blueprints.NoteSeen(name);
            UiWindowExtensions.Settle();
        }

        var card = Container(window, "sc.blueprints");
        var add = card.Shown<Button>().Where(b => names.Contains(b.CommandParameter) && b.Content is "Add").ToList();
        Assert.Equal(names, add.Select(b => b.CommandParameter));
        var at = add.Select(b => b.BoundsIn(card)).ToList();
        Assert.All(at, b => Assert.True(b.Height > 0 && new Rect(card.Bounds.Size).Contains(b), $"{b} is outside the card, {card.Bounds.Size}"));
        Assert.All(at.Zip(at.Skip(1)), p => Assert.True(p.First.Bottom <= p.Second.Top, "two rows overlap"));
        window.Close();
    });

    private static MainWindow Open(UiApp app, double width, double height) => new MainWindow { DataContext = app.Main }.Open(width, height);

    private static MasonryPanel Panel(Window window) => window.GetVisualDescendants().OfType<MasonryPanel>().First();

    private static ScCardViewModel? Card(Control control)
        => control.GetSelfAndVisualAncestors().OfType<Control>().Select(c => c.DataContext).OfType<ScCardViewModel>().FirstOrDefault();

    private static Control Container(Window window, string id) => Panel(window).Children.Single(c => (c.DataContext as ScCardViewModel)?.Id == id);

    /// <summary>The column a card is drawn in, and how many cards are above it there.</summary>
    private static (int Column, int Row) Place(Window window, string id)
    {
        var (panel, card) = (Panel(window), Container(window, id));
        var column = panel.RenderedColumn(card);
        return (column, panel.Children.Count(c => c.IsVisible && c.Bounds.Top < card.Bounds.Top
            && panel.RenderedColumn(c) <= column && panel.RenderedColumn(c) + ((ScCardViewModel)c.DataContext!).ColumnSpan > column));
    }

    private static List<Button> HeaderButtons(Window window, string id)
        => Container(window, id).Shown<Button>().Where(b => b.Classes.Contains("overflow") || b.Classes.Contains("collapse")).ToList();

    private static void AssertFocusOn(Window window, string id, int button)
    {
        var expected = HeaderButtons(window, id)[button];
        Assert.Same(expected, window.Focused());
        Assert.Contains(":focus-visible", expected.Classes);
        Assert.True(new Rect(window.ClientSize).Contains(expected.BoundsIn(window)), "the focused button is off the screen");
    }

    /// <summary>What a player works with, not the parts a control's own template is made of.</summary>
    private static bool IsOperated(Control control)
        => control is Button or TextBox or ComboBox or Slider && control.TemplatedParent is null;

    private static void AssertTabStripFits(Window window)
        => Assert.All(window.Shown<Button>().Where(b => b.Classes.Contains("tab")), b => AssertInWidth(b, window));

    private static void AssertInWidth(Control control, Window window)
    {
        var at = control.BoundsIn(window);
        Assert.True(at.Width > 0 && at.Left >= 0 && at.Right <= window.ClientSize.Width + 0.5, $"{control} {control.Name} \"{control.SpokenName()}\" spans {at.Left:0}-{at.Right:0}");
    }
}
