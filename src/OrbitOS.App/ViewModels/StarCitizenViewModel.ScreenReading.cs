using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexus.Core.Telemetry;
using OrbitOS.App.Services;
using OrbitOS.App.Services.Blueprints;
using OrbitOS.App.Services.Mining;
using OrbitOS.App.Services.ScreenReading;
using OrbitOS.App.Settings;
using SignalThread.Orbit.Telemetry;

namespace OrbitOS.App.ViewModels;

/// <summary>What can be read off the screen, each on its own switch.</summary>
public enum ScreenFeature
{
    /// <summary>The blueprint selected at the fabricator.</summary>
    Fabricator,

    /// <summary>The ranks on the reputation page.</summary>
    Reputation,

    /// <summary>The signature on the scanner.</summary>
    Signature,

    /// <summary>The jobs at a refinery.</summary>
    Refinery,

    /// <summary>The contract selected on the contracts page.</summary>
    Contract,

    /// <summary>How full the salvage depot is.</summary>
    Salvage,
}

// What is read off the screen, and the cards it goes to. Off until the player turns it on, and never on sample data.
public sealed partial class StarCitizenViewModel
{
    /// <summary>Two times this close are the same job: the terminal shows minutes.</summary>
    private static readonly TimeSpan SameJob = TimeSpan.FromMinutes(2);

    /// <summary>How long after a job was done it is still worth saying so; OrbitOS may have been closed.</summary>
    private static readonly TimeSpan NewsFor = TimeSpan.FromMinutes(5);

    /// <summary>A finished job the player never took off the list goes by itself after this.</summary>
    private static readonly TimeSpan KeepJobs = TimeSpan.FromDays(7);

    /// <summary>What Game.log said about the jobs on the list that are done.</summary>
    private readonly Dictionary<SavedRefineryJob, RefineryOrder> _orderOfJob = [];

    private int? _lastSignature;
    private DepotReading? _depot;

    /// <summary>Reads the screens the player has on.</summary>
    internal ScreenReaders Screen { get; init; } = ScreenReaders.CreateForPlatform(ScOverlayContent.GameProcessNames);

    /// <summary>Puts a line on the overlay, and speaks it when asked to. Null: nobody does.</summary>
    internal Action<string, bool>? Announce { get; init; }

    /// <summary>The ranks the player has with each faction.</summary>
    public ScReputationViewModel Reputation { get; private set; } = null!;

    /// <summary>What the signature reader is doing, or "" while it is off.</summary>
    [ObservableProperty] private string _signatureStatus = "";
    [ObservableProperty] private bool _canTurnOnSignature;
    /// <summary>What the refinery reader is doing, or "" while it is off.</summary>
    [ObservableProperty] private string _refineryStatus = "";
    [ObservableProperty] private bool _canTurnOnRefinery;
    /// <summary>Why the last choice made on the Mining card did not fully take; empty when it did.</summary>
    [ObservableProperty] private string _miningReaderProblem = "";

    /// <summary>How full the salvage depot was when it was last read, or "".</summary>
    [ObservableProperty] private string _salvageDepot = "";
    /// <summary>What the salvage reader is doing, or "" while it is off.</summary>
    [ObservableProperty] private string _salvageReaderStatus = "";
    [ObservableProperty] private bool _canTurnOnSalvage;
    /// <summary>Why the last choice made on the Salvage card did not fully take; empty when it did.</summary>
    [ObservableProperty] private string _salvageReaderProblem = "";

    /// <summary>The player's refinery jobs, the one done first at the top.</summary>
    public ObservableCollection<ScRefineryJobRow> RefineryJobs { get; } = new();

    private void InitReputation() => Reputation = new ScReputationViewModel(() => _settings().Reputation, () => _saveSettings?.Invoke());

    /// <summary>On start: the saved ranks and jobs, or sample ones.</summary>
    private void ShowReputation()
    {
        Reputation.Show(OnSample ? ScSampleScreen.Reputation(Clock()) : null);
        ShowRefineryJobs();
        ShowDepot(OnSample ? new(4, 13) : null);
    }

    private bool IsWanted(ScreenFeature feature) => !OnSample && feature switch
    {
        ScreenFeature.Fabricator => _settings().WatchFabricatorScreen,
        ScreenFeature.Reputation => _settings().ReadReputationScreen,
        ScreenFeature.Signature => _settings().ReadScannerSignature,
        ScreenFeature.Contract => _settings().ReadContractScreen,
        ScreenFeature.Salvage => _settings().ReadSalvageDepot,
        _ => _settings().ReadRefineryScreen,
    };

    private ScreenPage PageOf(ScreenFeature feature) => feature switch
    {
        ScreenFeature.Fabricator => Screen.Fabricator,
        ScreenFeature.Reputation => Screen.Reputation,
        ScreenFeature.Signature => Screen.Signature,
        ScreenFeature.Contract => Screen.Contract,
        ScreenFeature.Salvage => Screen.Salvage,
        _ => Screen.Refinery,
    };

    private bool CanTurnOn(ScreenFeature feature) => !OnSample && Screen.IsSupported && !IsWanted(feature);

    /// <summary>UI thread, on every tick: turns the readers on and off as the settings say, and shows what they read.</summary>
    internal void PumpScreen(ScTelemetrySnapshot? snap = null)
    {
        if (!IsWanted(ScreenFeature.Fabricator) && Screen.StateOf(Screen.Fabricator) != ScreenWatch.Off) Blueprints.ClearSeen();
        Screen.Signature.Scanning = TelemetryLive && snap?.Actor?.OperatorMode is ScOperatorMode.Mining or ScOperatorMode.Scanning;
        Screen.Salvage.Salvaging = TelemetryLive && snap?.Actor?.OperatorMode is ScOperatorMode.Salvage;
        foreach (var feature in Enum.GetValues<ScreenFeature>()) Screen.Set(PageOf(feature), IsWanted(feature));

        while (Screen.Fabricator.TryTake(out var selected))
            if (IsWanted(ScreenFeature.Fabricator)) Blueprints.NoteSelected(selected);
        while (Screen.Reputation.TryTake(out var reading))
            if (!OnTestServer) Reputation.Note(reading, Clock());
        while (Screen.Signature.TryTake(out var rock)) NoteSignature(rock.Signature);
        while (Screen.Refinery.TryTake(out var refinery))
            if (!OnTestServer) NoteRefineryJobs(refinery);
        while (Screen.Contract.TryTake(out var contract)) NoteContract(contract);
        NoteContractShown(Screen.Contract.Shown);
        while (Screen.Salvage.TryTake(out var depot)) NoteDepot(depot);
        if (!OnSample && !IsWanted(ScreenFeature.Salvage)) ShowDepot(null);

        Blueprints.CanTurnOnReader = CanTurnOn(ScreenFeature.Fabricator);
        Blueprints.ReaderStatus = Status(ScreenFeature.Fabricator, "Watching the screen for the fabricator", "Reading the fabricator");
        Reputation.CanTurnOn = CanTurnOn(ScreenFeature.Reputation);
        Reputation.IsSupported = OnSample || Screen.IsSupported;
        Reputation.Status = Status(ScreenFeature.Reputation, "Watching the screen for the mobiGlas reputation page", "Reading the reputation page");
        CanTurnOnSignature = CanTurnOn(ScreenFeature.Signature);
        SignatureStatus = Status(ScreenFeature.Signature, "Reads the signature off the scanner while you scan or mine", "Reading the scanner");
        CanTurnOnRefinery = CanTurnOn(ScreenFeature.Refinery);
        RefineryStatus = Status(ScreenFeature.Refinery, "Watching the screen for a refinery's terminal", "Reading the refinery");
        CanTurnOnContract = CanTurnOn(ScreenFeature.Contract);
        ContractReaderStatus = Status(ScreenFeature.Contract, "Watching the screen for the mobiGlas contracts page", "Reading the contracts page");
        CanTurnOnSalvage = CanTurnOn(ScreenFeature.Salvage);
        SalvageReaderStatus = Status(ScreenFeature.Salvage, "Reads the depot off the salvage view while you salvage", "Reading the salvage view");
        if (!OnSample) CheckRefineryJobs();
    }

    private string Status(ScreenFeature feature, string waiting, string reading) => Screen.StateOf(PageOf(feature)) switch
    {
        ScreenWatch.Waiting => waiting,
        ScreenWatch.Reading => reading,
        ScreenWatch.Failed => "Could not read the screen, so it stopped. Turn it off and on to try again.",
        _ => "",
    };

    /// <summary>The player turned a reader on or off on its card.</summary>
    internal void SetReader(ScreenFeature feature, bool on)
    {
        var saved = _changeSettings(d => feature switch
        {
            ScreenFeature.Fabricator => d with { WatchFabricatorScreen = on },
            ScreenFeature.Reputation => d with { ReadReputationScreen = on },
            ScreenFeature.Signature => d with { ReadScannerSignature = on },
            ScreenFeature.Contract => d with { ReadContractScreen = on },
            ScreenFeature.Salvage => d with { ReadSalvageDepot = on },
            _ => d with { ReadRefineryScreen = on },
        });
        var problem = saved ? ""
            : on ? "Your choice was not saved, so the screen is not watched. Check the disk and try again."
            : "The screen is not watched any more, but that was not saved: it may be on again when OrbitOS restarts.";
        if (feature == ScreenFeature.Fabricator) Blueprints.ReaderProblem = problem;
        else if (feature == ScreenFeature.Reputation) Reputation.Problem = problem;
        else if (feature == ScreenFeature.Contract) ContractReaderProblem = problem;
        else if (feature == ScreenFeature.Salvage) SalvageReaderProblem = problem;
        else MiningReaderProblem = problem;
        PumpScreen(_feeds.Snapshot);
    }

    /// <summary>
    /// The player took something back: stop now what works on its own, instead of at the next tick. The settings
    /// already say so, but may not be written yet.
    /// </summary>
    internal void StopWhatWasTurnedOff()
    {
        FollowConsent();
        foreach (var feature in Enum.GetValues<ScreenFeature>())
        {
            if (IsWanted(feature) || Screen.StateOf(PageOf(feature)) == ScreenWatch.Off) continue;
            Screen.Set(PageOf(feature), false);
            if (feature == ScreenFeature.Fabricator) Blueprints.ClearSeen();
        }
    }

    /// <summary>A signature read off the scanner goes where the player would have typed it, and on the overlay.</summary>
    private void NoteSignature(int signature)
    {
        RockSignature = signature.ToString("N0", Inv);
        if (signature != _lastSignature) Announce?.Invoke($"{RockSignature}: {RockResult}", false);
        _lastSignature = signature;
    }

    /// <summary>The depot was read: on the card, and said once when it is full.</summary>
    internal void NoteDepot(DepotReading depot)
    {
        if (depot.IsFull && _depot?.IsFull != true) Announce?.Invoke($"Salvage depot full: {depot.Capacity} SCU", true);
        ShowDepot(depot);
    }

    private void ShowDepot(DepotReading? depot)
    {
        _depot = depot;
        SalvageDepot = depot is null ? "" : $"{depot.Filled} of {depot.Capacity} SCU ({100 * depot.Filled / depot.Capacity}%)";
    }

    /// <summary>
    /// Adds the jobs on the terminal, in place of the same ones read before, told by when they are done and what they make. The
    /// others stay: the terminal scrolls sideways, so it need not show all of them. Any stays until the player takes it off.
    /// </summary>
    internal void NoteRefineryJobs(RefineryReading reading)
    {
        var now = Clock();
        var jobs = _settings().RefineryJobs;
        var running = jobs.Where(j => j.DoneAt > now && string.Equals(j.Station, reading.Station, StringComparison.OrdinalIgnoreCase)).ToList();
        // The fullest first, so that one without materials does not take the place of another's.
        foreach (var read in reading.Jobs.OrderByDescending(j => j.Materials.Length))
        {
            var job = new SavedRefineryJob { Station = reading.Station, Materials = read.Materials, DoneAt = now + read.Left };
            // Jobs can be done at the same time. An ore or its amount can be missed, but is not taken for another.
            var same = running.Where(j => Apart(j) < SameJob && CanBeSame(read.Materials, j.Materials)).GroupBy(j => Unlike(read.Materials, j.Materials)).MinBy(g => g.Key)?.ToList();
            if (same is not null)
            {
                // No telling which it is, or whether it is one of them: those on the list stay as they are.
                if (read.Materials.Length == 0 || same.Any(j => j.Materials != same[0].Materials)) continue;
                var old = same.MinBy(Apart)!;
                running.Remove(old);
                jobs.Remove(old);
                if (old.Materials.Length > job.Materials.Length) job.Materials = old.Materials;   // this look missed some
            }
            jobs.Add(job);

            TimeSpan Apart(SavedRefineryJob j) => (job.DoneAt - j.DoneAt).Duration();
        }
        _saveSettings?.Invoke();
        ShowRefineryJobs();
    }

    /// <summary>Whether two reads can be of one job: one names all ores of the other, and no amount differs.</summary>
    private static bool CanBeSame(string a, string b)
    {
        Dictionary<string, string?> x = Ores(a), y = Ores(b);
        return (x.Keys.All(y.ContainsKey) || y.Keys.All(x.ContainsKey))
            && !x.Any(o => o.Value is not null && y.GetValueOrDefault(o.Key) is { } amount && amount != o.Value);
    }

    /// <summary>0 when two reads say the same, 1 when only an amount was missed, 2 when an ore was.</summary>
    private static int Unlike(string a, string b) => a == b ? 0 : Ores(a).Count == Ores(b).Count ? 1 : 2;

    /// <summary>The ores in "Gold 1,240 cSCU, Ice", each with its amount where there is one.</summary>
    private static Dictionary<string, string?> Ores(string materials)
        => materials.Split(", ", StringSplitOptions.RemoveEmptyEntries).Select(m => m.Split(' ')).DistinctBy(m => m[0], StringComparer.OrdinalIgnoreCase)
            .ToDictionary(m => m[0], m => m.ElementAtOrDefault(1), StringComparer.OrdinalIgnoreCase);

    /// <summary>Says when a job is done, and keeps the times on the card running.</summary>
    internal void CheckRefineryJobs()
    {
        var now = Clock();
        var jobs = _settings().RefineryJobs;
        var changed = jobs.RemoveAll(j => now - j.DoneAt > KeepJobs) > 0;
        foreach (var job in jobs.Where(j => !j.Announced && j.DoneAt <= now))
        {
            job.Announced = changed = true;
            if (now - job.DoneAt < NewsFor) AnnounceJob(job);
        }
        if (changed) _saveSettings?.Invoke();
        ShowRefineryJobs();
    }

    private void AnnounceJob(SavedRefineryJob job)
        => Announce?.Invoke($"Refinery job done at {job.Station}" + (job.Materials.Length > 0 ? $": {job.Materials}" : ""), true);

    /// <summary>
    /// Game.log says that a job is done: the one on the list that is meant, which says so itself, or null. The terminal shows
    /// minutes, so the two can be a little apart. A message that says "at" some place is only about a job there. One about
    /// several orders means more than one job, and one on a test server none: the list is of the live game.
    /// </summary>
    private SavedRefineryJob? KnownRefineryJob(string text, DateTimeOffset at)
    {
        var place = text.LastIndexOf(" at ", StringComparison.OrdinalIgnoreCase) is >= 0 and var i ? BlueprintCatalog.Plain(text[(i + 4)..]) : "";
        if (OnSample || OnTestServer || text.Contains("work orders", StringComparison.OrdinalIgnoreCase) || _settings().RefineryJobs.Where(j => (j.DoneAt - at).Duration() < SameJob && IsThere(j.Station)).MinBy(j => (j.DoneAt - at).Duration()) is not { } job) return null;
        if (!job.Announced) job.DoneAt = at;   // said at the next tick
        return job;

        // Either can be the short form of the other: "ARC-L1", "ARC-L1 Wide Forest Station".
        bool IsThere(string station) => place.Length == 0 || BlueprintCatalog.Plain(station) is var plain
            && (plain.StartsWith(place, StringComparison.Ordinal) || place.StartsWith(plain, StringComparison.Ordinal));
    }

    private void ShowRefineryJobs()
    {
        var now = Clock();
        var rows = (OnSample ? ScSampleScreen.RefineryJobs(now) : _settings().RefineryJobs).OrderBy(j => j.DoneAt)
            .Select(j => new ScRefineryJobRow(j, j.Station, j.Materials, j.DoneAt <= now,
                j.DoneAt <= now ? "Done" : $"{Elapsed(j.DoneAt - now)} left, done at {j.DoneAt.ToLocalTime().ToString(j.DoneAt.ToLocalTime().Date == now.ToLocalTime().Date ? "HH:mm" : "ddd HH:mm", Inv)}")).ToList();
        if (rows.Select(r => (r.Job, r.Time)).SequenceEqual(RefineryJobs.Select(r => (r.Job, r.Time)))) return;
        RefineryJobs.Clear();
        foreach (var row in rows) RefineryJobs.Add(row);
    }

    [RelayCommand]
    private void RemoveRefineryJob(ScRefineryJobRow? row)
    {
        if (row is null || !_settings().RefineryJobs.Remove(row.Job)) return;
        if (_orderOfJob.Remove(row.Job, out var order)) CollectRefineryOrder(order);   // or the log brings it back at the next start
        _saveSettings?.Invoke();
        ShowRefineryJobs();
    }
}

/// <summary>One refinery job on the Mining card.</summary>
public sealed record ScRefineryJobRow(SavedRefineryJob Job, string Station, string Materials, bool IsDone, string Time);
