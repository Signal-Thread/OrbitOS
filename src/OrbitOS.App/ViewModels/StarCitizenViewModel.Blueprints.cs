using Nexus.Core.Telemetry;
using OrbitOS.App.Services;
using OrbitOS.App.Services.Blueprints;
using SignalThread.Orbit.GameLog;
using StarCitizen.Community.Wiki;

namespace OrbitOS.App.ViewModels;

// The Blueprints card: its lookups go to the Star Citizen Wiki, or to sample data in developer mode, where the player's
// own choice and list are neither shown nor changed.
public sealed partial class StarCitizenViewModel
{
    private OwnedBlueprints _owned = null!;
    private Task<SavedLogResult>? _savedLogs;

    /// <summary>Chosen blueprints and the missions that reward them, and the ones the player has.</summary>
    public ScBlueprintsViewModel Blueprints { get; private set; } = null!;

    /// <summary>Reads the fabricator's screen while the player has that on.</summary>
    internal FabricatorWatcher Fabricator { get; init; } = FabricatorWatcher.CreateForPlatform(ScOverlayContent.GameProcessNames);

    private void InitBlueprints(Action? saveSettings)
    {
        _saveSettings = saveSettings;
        Blueprints = new ScBlueprintsViewModel(
            text => _runningDev ? Task.FromResult<IReadOnlyList<ScBlueprint>?>(ScSampleBlueprints.Search(text)) : Wiki.Value.SearchBlueprintsAsync(text),
            name => _runningDev ? Task.FromResult<IReadOnlyList<ScBlueprintMission>?>(ScSampleBlueprints.MissionsFor(name)) : Wiki.Value.GetBlueprintMissionsAsync(name),
            () => _runningDev || _settings().UseCommunityData ? null : "Online lookups are off in Settings.",
            wanted =>
            {
                if (_runningDev) return;
                _settings().WantedBlueprints = [.. wanted];
                saveSettings?.Invoke();
            },
            BlueprintCatalog.Default);
        LoadBlueprints();
    }

    private void LoadBlueprints()
    {
        _owned = _runningDev ? new OwnedBlueprints(ScSampleBlueprints.Owned(), () => { })
            : new OwnedBlueprints(_settings().OwnedBlueprints, () => _saveSettings?.Invoke());
        _owned.Changed += () => Crafting?.ShowHits();   // null while the cards are being made
        Blueprints.Load(_runningDev ? ScSampleBlueprints.Wanted() : _settings().WantedBlueprints, _owned);
    }

    /// <summary>On start: the player's choice, or the sample one, with its missions.</summary>
    private void ShowBlueprints()
    {
        LoadBlueprints();
        if (_runningDev)
            foreach (var name in ScSampleBlueprints.Seen()) Blueprints.NoteSeen(name);
        Blueprints.LoadMissionsAsync().Forget("Star Citizen: blueprint missions");
    }

    private void NoteBlueprint(GameLogEvent e)
    {
        if (e is BlueprintReceived b && !(_tailer is { } t && SavedLogBlueprints.IsTestChannel(t.Path)))
            _owned.Received([(b.Blueprint, b.Timestamp)]);
    }

    /// <summary>Starts looking through the logs of earlier sessions that were not read before.</summary>
    private void ReadSavedLogs(string logPath, CancellationToken ct)
    {
        var after = _settings().SavedLogsReadUpTo;
        _savedLogs = Task.Run(() => SavedLogBlueprints.Read(logPath, after, ct), CancellationToken.None);
        _savedLogs.Forget("Blueprints: read the saved logs");
    }

    /// <summary>UI thread, on every tick: what the saved logs had, and what the fabricator reader saw.</summary>
    internal void PumpBlueprints()
    {
        if (_savedLogs is { IsCompleted: true } done)
        {
            _savedLogs = null;
            if (done.IsCompletedSuccessfully && done.Result is { } result && result.ReadUpTo != _settings().SavedLogsReadUpTo)
            {
                _settings().SavedLogsReadUpTo = result.ReadUpTo;
                _owned.Received(result.Blueprints);
                _saveSettings?.Invoke();
            }
        }

        var on = !_runningDev && _settings().WatchFabricatorScreen;
        if (!on && Fabricator.State != FabricatorWatch.Off) Blueprints.ClearSeen();
        Fabricator.Set(on);
        while (Fabricator.TryTake(out var name)) Blueprints.NoteSeen(name);
        Blueprints.CanTurnOnReader = !_runningDev && !on && Fabricator.IsSupported;
        Blueprints.ReaderStatus = Fabricator.State switch
        {
            FabricatorWatch.Waiting => "Watching the screen for the fabricator",
            FabricatorWatch.Reading => "Reading the fabricator",
            FabricatorWatch.Failed => "Could not read the screen, so it stopped. Turn it off and on to try again.",
            _ => "",
        };
    }

    /// <summary>The player turned the fabricator reader on or off on the card.</summary>
    internal void SetFabricatorReader(bool on)
    {
        var saved = _changeSettings(d => d with { WatchFabricatorScreen = on });
        Blueprints.ReaderProblem = saved ? ""
            : on ? "Your choice was not saved, so the screen is not watched. Check the disk and try again."
            : "The screen is not watched any more, but that was not saved: it may be on again when OrbitOS restarts.";
        PumpBlueprints();
    }

    /// <summary>
    /// The player took something back: stop now what works on its own thread, instead of at the next tick. The settings
    /// already say so, but may not be written yet.
    /// </summary>
    internal void StopWhatWasTurnedOff()
    {
        if (_settings().WatchFabricatorScreen || Fabricator.State == FabricatorWatch.Off) return;
        Fabricator.Set(false);
        Blueprints.ClearSeen();
    }
}
