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

    private void InitBlueprints(Action? saveSettings)
    {
        _saveSettings = saveSettings;
        Blueprints = new ScBlueprintsViewModel(
            (text, ct) => OnSample ? Task.FromResult<IReadOnlyList<ScBlueprint>?>(ScSampleBlueprints.Search(text)) : Community.Wiki.SearchBlueprintsAsync(text, ct),
            (name, ct) => OnSample ? Task.FromResult<IReadOnlyList<ScBlueprintMission>?>(ScSampleBlueprints.MissionsFor(name)) : Community.Wiki.GetBlueprintMissionsAsync(name, ct),
            _lookups,
            wanted =>
            {
                if (OnSample) return;
                _settings().WantedBlueprints = [.. wanted];
                saveSettings?.Invoke();
            },
            BlueprintCatalog.Default, MissionAreas.Default);
        LoadBlueprints();
    }

    private void LoadBlueprints()
    {
        _owned = OnSample ? new OwnedBlueprints(ScSampleBlueprints.Owned(), () => { })
            : new OwnedBlueprints(_settings().OwnedBlueprints, () => _saveSettings?.Invoke());
        _owned.Changed += () => Crafting?.ShowHits();   // null while the cards are being made
        Blueprints.Load(OnSample ? ScSampleBlueprints.Wanted() : _settings().WantedBlueprints, _owned);
    }

    /// <summary>On start: the player's choice, or the sample one, with its missions.</summary>
    private void ShowBlueprints()
    {
        LoadBlueprints();
        if (OnSample)
            foreach (var name in ScSampleBlueprints.Seen()) Blueprints.NoteSeen(name);
        Blueprints.LoadMissionsAsync().Forget("Star Citizen: blueprint missions");
    }

    private void NoteBlueprint(GameLogEvent e)
    {
        if (e is BlueprintReceived b && !OnTestServer)
            _owned.Received([(b.Blueprint, b.Timestamp)]);
    }

    /// <summary>Starts looking through the logs of earlier sessions that were not read before.</summary>
    private void ReadSavedLogs(string logPath, CancellationToken ct)
    {
        var after = _settings().SavedLogsReadUpTo;
        _savedLogs = Task.Run(() => SavedLogBlueprints.Read(logPath, after, ct), CancellationToken.None);
        _savedLogs.Forget("Blueprints: read the saved logs");
    }

    /// <summary>UI thread, on every tick: what the saved logs had.</summary>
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
    }
}
