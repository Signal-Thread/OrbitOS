using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Nexus.Core.Telemetry;
using OrbitOS.App.Services;
using StarCitizen.Community.Uex;
using StarCitizen.Community.Wiki;
using SignalThread.Orbit.GameLog;
using SignalThread.Orbit.Telemetry;

namespace OrbitOS.App.ViewModels;

/// <summary>
/// The combat card (warning lights, weapons, countermeasures, assists) and the two cards fed by community
/// data: ship specs from the Star Citizen Wiki API (looked up when the ship changes) and trade routes from
/// UEX Corp (only when the player asks; see StarCitizenViewModel.Trade.cs). Both lookups are off when <c>UseCommunityData</c> is off, which is the
/// default. The spec lookup sends only the ship class name; the price lookup sends nothing about the player
/// (whole lists are downloaded and the planning runs here).
/// </summary>
public sealed partial class StarCitizenViewModel
{
    private static readonly Lazy<ScWikiClient> Wiki = new(() => new ScWikiClient(
        options: new ScWikiClientOptions { UserAgent = OrbitOSApp.Identity.UserAgent("Wiki") }));
    private static readonly Lazy<UexClient> Uex = new(() => new UexClient(Environment.GetEnvironmentVariable("UEX_API_TOKEN"),
        options: new UexClientOptions { UserAgent = OrbitOSApp.Identity.UserAgent("Uex") }));

    private readonly OnlineLookups _lookups;
    private string? _lookupsBlocked;
    private string _combatKey = "";

    // --- combat
    [ObservableProperty] private bool _hasCombat;
    [ObservableProperty] private string _weaponGroup = "—";
    [ObservableProperty] private string _countermeasures = "—";
    [ObservableProperty] private string _assists = "—";
    /// <summary>Warning lights that are lit, when the ship sent no full warning panel.</summary>
    public ObservableCollection<string> CombatLines { get; } = new();

    /// <summary>What the Wiki knows about the ship being flown.</summary>
    public ScShipSpecsViewModel Specs { get; private set; } = null!;

    private void InitSpecs()
    {
        Specs = new ScShipSpecsViewModel((ship, ct) => Wiki.Value.GetVehicleAsync(ship, ct), _lookups);
        Specs.Changed += () => { if (!_runningDev) CargoGrid.OwnShipChanged(Specs.Ship); };
        Specs.Found += () => CargoGrid.OwnShipFound(Specs.Specs);
    }

    /// <summary>
    /// Every tick, and at once when the player takes something back: ends what is no longer allowed, and has the cards
    /// say what is possible now.
    /// </summary>
    private void FollowConsent()
    {
        TradeLog.FollowConsent();
        var blocked = _lookups.Blocked;
        if (blocked == _lookupsBlocked) return;
        _lookupsBlocked = blocked;
        if (blocked is not null)
        {
            _lookups.CancelAll();
            CargoGrid.LookupsOff(blocked);
        }
        // The same as at the start: load what the player chose, or say why it is not loaded.
        Blueprints.LoadMissionsAsync().Forget("Star Citizen: blueprint missions");
        Crafting.LookUpAsync().Forget("Star Citizen: crafting");
    }

    private void ShowCombatAndCommunity(ScTelemetrySnapshot? snap)
    {
        var v = snap?.Vehicle;
        FollowActivity(ActivityOf(snap));
        HasCombat = v is not null;
        var lines = new List<string>();
        if (v is not null)
        {
            // Lit warning lights, only when the ship sent no full panel (the Flight card draws that one).
            if (v.Annunciators is null)
                foreach (var (name, w) in v.Warnings.OrderByDescending(kv => kv.Value >= ScWarning.MajorFlashing).ThenBy(kv => kv.Key, StringComparer.Ordinal))
                    lines.Add($"{(w >= ScWarning.MajorFlashing ? "▲" : "△")} {name} {(w is ScWarning.MajorFlashing or ScWarning.MinorFlashing ? "flashing" : "on")}");
            Assists = v.ActiveAssists.Count > 0 ? string.Join(", ", v.ActiveAssists) : "none";
        }
        else Assists = "—";
        if (snap?.Weapons is { } wp)
        {
            WeaponGroup = wp.Preset;
            Countermeasures = $"{Count(wp.Decoys)} decoys · {Count(wp.Noise)} noise";
            // Each weapon is drawn as a tile on the loadout diagram (StarCitizenViewModel.Loadout.cs).
        }
        else { WeaponGroup = "—"; Countermeasures = "—"; }
        SyncLines(CombatLines, lines, ref _combatKey);

        Specs.FollowAsync(SpecLookupKey(v?.ClassName, _session.CurrentShip), _runningDev).Forget("Star Citizen: ship specs");
        FollowTrade(snap);
    }

    /// <summary>
    /// The only thing a spec lookup sends to the Wiki: a ship class name (telemetry's, else the Game.log's
    /// piloted ship class), never the vehicle's display name, which the player may have chosen. Null: no
    /// lookup. Star Citizen Developer Terms: only static identifiers leave the PC (#384).
    /// </summary>
    internal static string? SpecLookupKey(string? telemetryClassName, string? logShipClass) =>
        !string.IsNullOrWhiteSpace(telemetryClassName) ? telemetryClassName.Trim()
        : !string.IsNullOrWhiteSpace(logShipClass) ? logShipClass.Trim()
        : null;

    private static string Count(uint? n) => n?.ToString(CultureInfo.InvariantCulture) ?? "?";
}
