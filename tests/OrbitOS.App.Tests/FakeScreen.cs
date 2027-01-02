using Nexus.UI.Telemetry;
using OrbitOS.App.Services.ScreenReading;
using OrbitOS.App.Settings;
using OrbitOS.App.ViewModels;
using SkiaSharp;

namespace OrbitOS.App.Tests;

/// <summary>A game window for the screen readers: one answer for the first part each looks at, another for the rest.</summary>
internal sealed class FakeScreen : IScreenReader
{
    public ScreenLine[]? Top { get; set; }
    public ScreenLine[]? Rest { get; set; } = [];
    /// <summary>The smaller part of the fabricator's details; the same lines as the rest unless set.</summary>
    public ScreenLine[]? Name { get; init; }
    public SKBitmap? Picture { get; init; }
    public Exception? Problem { get; set; }
    public Action? OnRead { get; set; }
    public List<ScreenArea> Asked { get; } = [];
    public bool IsSupported { get; init; } = true;

    public IReadOnlyList<ScreenLine>? Read(ScreenArea area, Action<SKBitmap, IReadOnlyList<ScreenLine>>? look = null)
    {
        lock (Asked) Asked.Add(area);
        OnRead?.Invoke();
        if (Problem is not null) throw Problem;
        var lines = area == Services.Blueprints.FabricatorScreen.Heading || area == Services.Reputation.ReputationScreen.Tabs
            || area == Services.Mining.SignaturePage.Area || area == Services.Mining.RefineryScreen.Heading
            || area == Services.Contracts.ContractScreen.Tabs ? Top
            : area == Services.Blueprints.FabricatorScreen.Name ? Name ?? Rest : Rest;
        if (lines is not null && Picture is not null) look?.Invoke(Picture, lines);
        return lines;
    }

    public void Dispose() { }

    // The dashboard with its changes going through the real transaction, as in the app.
    public static StarCitizenViewModel Dashboard(OrbitOSSettings settings, FakeScreen screen, Func<OrbitOSSettings, bool> trySave, Action<string, bool>? announce = null)
    {
        StarCitizenViewModel? vm = null;
        var effects = new StopOnOptOut(() => vm!.StopWhatWasTurnedOff());
        var coordinator = new SettingsCoordinator(settings, trySave, effects, new UsageStats(() => false));
        return vm = new StarCitizenViewModel(() => settings,
            changeSettings: edit => coordinator.TryApply(edit, countToggles: false))
        { Screen = new(screen), Announce = announce };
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
}
