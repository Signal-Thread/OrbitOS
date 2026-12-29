using Nexus.Core.Telemetry;
using OrbitOS.App.Services;
using SignalThread.Orbit.GameLog;
using StarCitizen.Community.Wiki;

namespace OrbitOS.App.ViewModels;

// The Blueprints card: its lookups go to the Star Citizen Wiki, or to sample data in developer mode, where the player's
// own choice is neither shown nor changed.
public sealed partial class StarCitizenViewModel
{
    /// <summary>Chosen blueprints and the missions that reward them.</summary>
    public ScBlueprintsViewModel Blueprints { get; private set; } = null!;

    private void InitBlueprints(Action? saveSettings)
    {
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
            name => _session.Blueprints.Any(b => ScBlueprintsViewModel.SameName(b, name)));
        Blueprints.Load(_settings().WantedBlueprints);
    }

    /// <summary>On start: the player's choice, or the sample one, with its missions.</summary>
    private void ShowBlueprints()
    {
        Blueprints.Load(_runningDev ? ScSampleBlueprints.Wanted() : _settings().WantedBlueprints);
        Blueprints.LoadMissionsAsync().Forget("Star Citizen: blueprint missions");
    }

    private void NoteBlueprint(GameLogEvent e)
    {
        if (e is BlueprintReceived b) Blueprints.NoteReceived(b.Blueprint);
    }
}
