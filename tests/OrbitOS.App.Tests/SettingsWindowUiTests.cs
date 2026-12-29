using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Nexus.Core.Secrets;
using Nexus.Core.Telemetry;
using OrbitOS.App.Views;

namespace OrbitOS.App.Tests;

/// <summary>The settings window laid out for real: its tabs, its narrow size and a save that fails.</summary>
[Collection(HeadlessUiCollection.Name)]
public sealed class SettingsWindowUiTests(HeadlessUi ui)
{
    /// <summary>The narrowest it is used at, Steam Deck's screen, and the size it opens at.</summary>
    public static TheoryData<double, double> Sizes => new() { { 400, 720 }, { 1200, 720 }, { 880, 720 } };

    [Theory, MemberData(nameof(Sizes))]
    public Task Every_tab_opens_and_nothing_on_it_is_cut_off_at_the_side(double width, double height) => ui.Run(() =>
    {
        using var app = new UiApp();
        var window = new SettingsWindow(app.Boot, app.Main).Open(width, height);
        var tabs = window.Shown<TabControl>().Single();
        Assert.Equal(6, tabs.ItemCount);

        for (var i = 0; i < tabs.ItemCount; i++)
        {
            tabs.SelectedIndex = i;
            UiWindowExtensions.Settle();
            var page = Assert.IsType<ScrollViewer>(tabs.SelectedContent);
            Assert.True(page.IsEffectivelyVisible && page.Bounds.Height > 100);
            // A text box scrolls its own text, so its placeholder may be longer than it is.
            var controls = page.Shown<Control>().Where(c => c.Name != "PART_Placeholder"
                && c is (Button or TextBox or Slider or ComboBox or NumericUpDown or TextBlock)).ToList();
            Assert.NotEmpty(controls);
            Assert.All(controls, c => AssertInWidth(c, window));
        }
        window.Close();
    });

    [Theory, MemberData(nameof(Sizes))]
    public Task Save_and_Close_are_whole_and_inside_the_window(double width, double height) => ui.Run(() =>
    {
        using var app = new UiApp();
        var window = new SettingsWindow(app.Boot, app.Main).Open(width, height);

        foreach (var name in new[] { "Send feedback", "Open logs", "Close", "Save" })
            Assert.True(new Rect(window.ClientSize).Contains(ActionButton(window, name).BoundsIn(window)), name);
        window.Close();
    });

    [Fact]
    public Task A_failed_save_keeps_the_window_open_with_the_reason_and_Save_in_reach() => ui.Run(() =>
    {
        using var app = new UiApp();
        var window = new SettingsWindow(app.Boot, app.Main).Open(400, 720);
        var closed = false;
        window.Closed += (_, _) => closed = true;
        var advice = window.FindControl<CheckBox>("ShieldAdviceToggle")!;
        advice.IsChecked = true;
        app.BreakSaving();
        try
        {
            var save = ActionButton(window, "Save");
            save.Focus(NavigationMethod.Tab);
            window.Press(PhysicalKey.Enter);

            Assert.False(closed);
            var problem = window.FindControl<TextBlock>("SaveProblem")!;
            Assert.True(problem.IsEffectivelyVisible);
            Assert.StartsWith("Not saved", problem.Text, StringComparison.Ordinal);
            AssertInWidth(problem, window);
            Assert.True(new Rect(window.ClientSize).Contains(save.BoundsIn(window)));
            Assert.Same(save, window.Focused());
            Assert.True(advice.IsChecked); // what the player chose is still there to try again

            Directory.Delete(app.Boot.Store.Path);
            window.Press(PhysicalKey.Enter);

            Assert.True(closed);
            Assert.True(app.Boot.Store.Peek().ShieldAdvice);
        }
        finally
        {
            UserPrompts.Clear("Settings: save"); // shared with the other tests
        }
    });

    [Fact]
    public Task A_locked_keyring_says_so_and_unlocking_fills_in_the_keys_but_not_over_what_was_typed() => ui.Run(() =>
    {
        using var app = new UiApp();
        app.Vault.Values["uex-app-token"] = "stored-token";
        app.Vault.Values["uex-secret-key"] = "stored-key";
        app.Vault.State = SecretOutcome.Locked;
        var window = new SettingsWindow(app.Boot, app.Main).Open(400, 720);
        var (token, key) = (window.FindControl<TextBox>("UexTokenBox")!, window.FindControl<TextBox>("UexKeyBox")!);
        Assert.False(token.IsEnabled);

        app.LoadSecrets();
        Assert.True(token.IsEnabled);
        var notice = window.FindControl<TextBlock>("SecretsNotice")!;
        Assert.True(notice.IsEffectivelyVisible);
        Assert.StartsWith("Your keyring is locked.", notice.Text, StringComparison.Ordinal);
        AssertInWidth(notice, window);
        Assert.True(new Rect(window.ClientSize).Contains(ActionButton(window, "Save").BoundsIn(window)));

        token.Text = "typed-token";
        app.Vault.UnlocksWhenAsked = true;
        ActionButton(window, "Unlock and try again").Focus(NavigationMethod.Tab);
        window.Press(PhysicalKey.Enter);
        Assert.True(SpinWait.SpinUntil(() => { UiWindowExtensions.Settle(); return !notice.IsEffectivelyVisible; }, TimeSpan.FromSeconds(30)));
        Assert.Equal(("typed-token", "stored-key"), (token.Text, key.Text));
        window.Close();
    });

    [Fact]
    public Task Saving_before_the_keys_were_read_leaves_them_alone() => ui.Run(() =>
    {
        using var app = new UiApp();
        app.Vault.Values["uex-app-token"] = "stored-token";
        var window = new SettingsWindow(app.Boot, app.Main).Open(880, 720);
        ActionButton(window, "Save").Focus(NavigationMethod.Tab);
        window.Press(PhysicalKey.Enter);
        app.LoadSecrets();
        Assert.Equal("stored-token", app.Boot.Settings.UexTradeLog.AppToken);
        Assert.Equal("stored-token", app.Vault.Values["uex-app-token"]);
    });

    [Fact]
    public Task Choosing_the_game_folder_says_what_it_finds_and_Save_follows_it() => ui.Run(() =>
    {
        using var app = new UiApp();
        var folder = Directory.CreateTempSubdirectory("orbitos-game-");
        try
        {
            var window = new SettingsWindow(app.Boot, app.Main).Open(400, 720);
            var (box, line) = (window.FindControl<TextBox>("GameLogBox")!, window.FindControl<TextBlock>("GameLogLine")!);
            // It is looked for in the background.
            void Type(string text, string expected)
            {
                box.Text = text;
                SpinWait.SpinUntil(() => { UiWindowExtensions.Settle(); return line.Text?.StartsWith(expected, StringComparison.Ordinal) == true; }, TimeSpan.FromSeconds(30));
                Assert.StartsWith(expected, line.Text, StringComparison.Ordinal);
            }

            Type(Path.Combine(folder.FullName, "no-such"), "There is no such folder.");
            Type(folder.FullName, "No Game.log in this folder.");
            var live = Directory.CreateDirectory(Path.Combine(folder.FullName, "LIVE")).FullName;
            Type(live, "Not there yet:");
            var log = Path.Combine(live, "Game.log");
            File.WriteAllText(log, "");
            Type(folder.FullName + " ", "Will follow: " + log);

            var again = 0;
            app.Boot.GameSourceChanged += () => again++;
            ActionButton(window, "Save").Focus(NavigationMethod.Tab);
            window.Press(PhysicalKey.Enter);
            Assert.Equal(1, again);
            Assert.Equal(folder.FullName, app.Boot.Store.Peek().GameLogPath);
        }
        finally { folder.Delete(recursive: true); }
    });

    [Fact]
    public Task A_damaged_copy_with_keys_is_pointed_out_and_can_be_deleted() => ui.Run(() =>
    {
        using var app = new UiApp();
        var copy = app.Boot.Store.Path + ".corrupt-1";
        File.WriteAllText(copy, "{\"TelemetryPassphrase\":\"made-up\",");
        app.Boot.Save();
        app.LoadSecrets();
        var window = new SettingsWindow(app.Boot, app.Main).Open(400, 720);
        var notice = window.FindControl<TextBlock>("SecretsNotice")!;
        Assert.Contains("damaged copy", notice.Text);
        AssertInWidth(notice, window);
        var delete = ActionButton(window, "Delete the old copy");
        AssertInWidth(delete, window);

        delete.Focus(NavigationMethod.Tab);
        window.Press(PhysicalKey.Enter);
        Assert.True(SpinWait.SpinUntil(() => { UiWindowExtensions.Settle(); return !notice.IsEffectivelyVisible; }, TimeSpan.FromSeconds(30)));
        Assert.False(File.Exists(copy));
        window.Close();
    });

    [Fact]
    public Task Trying_again_says_it_did_not_help_only_when_it_did_not() => ui.Run(() =>
    {
        using var app = new UiApp();
        File.WriteAllText(app.Boot.Store.Path + ".corrupt-1", "{\"TelemetryPassphrase\":\"made-up\",");
        app.Boot.Save();
        app.Vault.Values["uex-app-token"] = "stored-token";
        app.Vault.State = SecretOutcome.Locked;
        app.LoadSecrets();
        var window = new SettingsWindow(app.Boot, app.Main).Open(400, 720);
        var notice = window.FindControl<TextBlock>("SecretsNotice")!;

        ActionButton(window, "Unlock and try again").Focus(NavigationMethod.Tab);
        window.Press(PhysicalKey.Enter);
        Assert.True(SpinWait.SpinUntil(() => { UiWindowExtensions.Settle(); return notice.Text!.EndsWith("did not help.", StringComparison.Ordinal); },
            TimeSpan.FromSeconds(30)));

        // Unlocked: what is left is the old copy, which is no failure.
        app.Vault.UnlocksWhenAsked = true;
        var button = ActionButton(window, "Unlock and try again");
        button.Focus(NavigationMethod.Tab);
        window.Press(PhysicalKey.Enter);
        Assert.True(SpinWait.SpinUntil(() => { UiWindowExtensions.Settle(); return notice.Text!.Contains("damaged copy", StringComparison.Ordinal); },
            TimeSpan.FromSeconds(30)));
        Assert.True(SpinWait.SpinUntil(() => { UiWindowExtensions.Settle(); return button.IsEnabled; }, TimeSpan.FromSeconds(30)));
        Assert.DoesNotContain("did not help", notice.Text);
        window.Close();
    });

    private static Button ActionButton(Window window, string content)
        => window.Shown<Button>().Single(b => b is not ToggleButton && content.Equals(b.Content));

    private static void AssertInWidth(Control control, Window window)
    {
        var at = control.BoundsIn(window);
        Assert.True(at.Left >= 0 && at.Right <= window.ClientSize.Width + 0.5, $"{control} {control.Name} spans {at.Left:0}-{at.Right:0}");
    }
}
