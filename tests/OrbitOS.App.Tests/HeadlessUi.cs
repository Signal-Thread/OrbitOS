using System.Reflection;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OrbitOS.App.Services;
using OrbitOS.App.Settings;
using OrbitOS.App.Telemetry;
using OrbitOS.App.ViewModels;

namespace OrbitOS.App.Tests;

/// <summary>
/// The tests that open real windows off-screen. Avalonia has one application and one UI thread per process, so they
/// share a session and run on their own, after the tests that run in parallel.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class HeadlessUiCollection : ICollectionFixture<HeadlessUi>
{
    public const string Name = "Headless UI";
}

/// <summary>Runs test bodies on Avalonia's headless UI thread, each with a fresh application.</summary>
public sealed class HeadlessUi : IAsyncDisposable
{
    private readonly HeadlessUnitTestSession _session = HeadlessUnitTestSession.StartNew(typeof(HeadlessUi));

    /// <summary>Found by name by the session. Real drawing, so text is measured with the app's own fonts.</summary>
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
        .WithInterFont();

    /// <summary>Runs <paramref name="body"/> on the UI thread; what it throws fails the test.</summary>
    public Task Run(Action body) => _session.Dispatch(body, TestContext.Current.CancellationToken);

    public ValueTask DisposeAsync() => _session.DisposeAsync();
}

/// <summary>
/// The app's windows over sample data and a temporary settings file. The feeds, the overlay, Discord and the update
/// check never start: <see cref="MainWindowViewModel.Start"/> is not called, and every setting that reaches out is off.
/// </summary>
internal sealed class UiApp : IDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("orbitos-ui-");

    public UiApp(Action<OrbitOSSettings>? configure = null)
    {
        var store = new OrbitOSSettingsStore(Path.Combine(_dir.FullName, "settings.json"));
        var settings = store.Load();
        settings.AutoDownloadUpdates = false;
        settings.UseCommunityData = false;
        settings.CommunityDataPrompted = true;
        settings.Discord.Enabled = false;
        settings.Overlay.Enabled = false;
        settings.Voice.Enabled = false;
        settings.KeybindBackup.Enabled = false;
        configure?.Invoke(settings);
        Boot = new Bootstrap(store, settings, new CrashReporting(), Vault, sampleData: true);
        Main = new MainWindowViewModel(Boot);
        Dashboard.Start();
        // The same scenario every run: aboard a ship, in a fight, so the cards that come and go are there.
        (typeof(StarCitizenViewModel).GetField("_sample", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("The dashboard's sample feed field was renamed.")).SetValue(Dashboard, new ScSampleFeed(seed: 5));
        for (var i = 0; i < 200 && !(Dashboard.HasShip && Dashboard.HasCombat); i++)
        {
            Dashboard.ShuffleCommand.Execute(null);
            Dashboard.Refresh();
        }
        Assert.True(Dashboard is { HasShip: true, HasCombat: true });
    }

    public Bootstrap Boot { get; }

    /// <summary>The credential store. Set it up, then call <see cref="LoadSecrets"/>.</summary>
    public FakeSecretStore Vault { get; } = new();

    /// <summary>Reads the secrets, as the app does when it starts.</summary>
    public void LoadSecrets()
    {
        var load = Boot.Secrets.LoadAsync();
        Assert.True(SpinWait.SpinUntil(() => { UiWindowExtensions.Settle(); return load.IsCompleted; }, TimeSpan.FromSeconds(30)));
        load.GetAwaiter().GetResult();
    }

    public MainWindowViewModel Main { get; }

    public StarCitizenViewModel Dashboard => Main.StarCitizen;

    /// <summary>From now on the settings file can't be written: a folder sits where it belongs.</summary>
    public void BreakSaving()
    {
        File.Delete(Boot.Store.Path);
        Directory.CreateDirectory(Boot.Store.Path);
    }

    public void Dispose()
    {
        Main.Dispose();
        _dir.Delete(recursive: true);
    }
}

/// <summary>What a test does to, and reads from, an open window.</summary>
internal static class UiWindowExtensions
{
    /// <summary>Opens at exactly this size, below the window's own minimum if need be.</summary>
    public static T Open<T>(this T window, double width, double height) where T : Window
    {
        (window.MinWidth, window.MinHeight, window.Width, window.Height) = (0, 0, width, height);
        window.Show();
        Settle();
        Assert.Equal(new Size(width, height), window.ClientSize);
        return window;
    }

    /// <summary>Runs everything queued on the UI thread, layout included.</summary>
    public static void Settle()
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>The controls of a type that are on screen or can be scrolled to.</summary>
    public static IEnumerable<T> Shown<T>(this Visual root) where T : Control
        => root.GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible);

    public static Rect BoundsIn(this Control control, Visual root)
        => new Rect(control.Bounds.Size).TransformToAABB(control.TransformToVisual(root)
            ?? throw new InvalidOperationException($"{control} is not in the window."));

    /// <summary>What a screen reader calls the control.</summary>
    public static string SpokenName(this Control control) => ControlAutomationPeer.CreatePeerForElement(control).GetName() ?? "";

    /// <summary>A key press and release, wherever the keyboard focus is.</summary>
    public static void Press(this Window window, PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPressQwerty(key, modifiers);
        if (window.IsVisible) window.KeyReleaseQwerty(key, modifiers); // the press may have closed it
        Settle();
    }

    public static Control? Focused(this Window window) => window.FocusManager?.GetFocusedElement() as Control;
}
