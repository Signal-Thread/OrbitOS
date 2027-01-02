using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Nexus.Core.Dashboard;
using Nexus.Core.Settings;

namespace OrbitOS.App.Settings;

/// <summary>
/// OrbitOS's settings document (<c>settings.json</c> in its own data folder): the shared sections from
/// <see cref="NexusSettings"/> (consent, updates, overlay, voice, keybind backup) plus Star Citizen's own.
/// Until the split (ADR 0001) these were EDNexus's <c>StarCitizen</c> section; the property names are kept, so
/// the first-run import from EDNexus (#408) can copy that section across as it is.
/// </summary>
public sealed class OrbitOSSettings : NexusSettings
{
    /// <summary>The game's <c>grpc.client.server.port</c>. Left at 2942, the value in the game's <c>user.cfg</c> is used when it sets one.</summary>
    public int TelemetryPort { get; set; } = 2942;

    /// <summary>
    /// Read the telemetry passphrase from the game's player profile (where the game saves it when Game
    /// Telemetry is turned on). On by default; <see cref="TelemetryPassphrase"/> is used when this is off
    /// or the profile has none.
    /// </summary>
    public bool ReadPassphraseFromGame { get; set; } = true;

    /// <summary>
    /// The telemetry passphrase pasted from the game (Options &gt; Comms, FOIP, VR &amp; Head Tracking). Only in memory:
    /// <see cref="AppSecrets"/> keeps it in the computer's credential store. Removed from crash reports. Null: none.
    /// </summary>
    [JsonIgnore]
    public string? TelemetryPassphrase { get; set; }

    /// <summary>There may be a stored passphrase, but the credential store did not give it. Never say "none" then.</summary>
    [JsonIgnore]
    public bool PassphraseUnreadable { get; internal set; }

    /// <summary>
    /// The passphrase as a version before #37 or the import from EDNexus put it in the settings file. Written back only
    /// while the credential store does not take it. Only <see cref="AppSecrets"/> reads it.
    /// </summary>
    [JsonInclude, JsonPropertyName(nameof(TelemetryPassphrase)), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    internal string? PassphraseInFile { get; set; }

    /// <summary>
    /// The Game.log to follow instead of the detected one, or a folder it is found in (see <c>GameLogPaths.Resolve</c>).
    /// Null: detect it.
    /// </summary>
    public string? GameLogPath { get; set; }

    /// <summary>
    /// Speak Star Citizen alerts (low oxygen, hull, quantum fuel before a jump...) through the voice callouts.
    /// Only has an effect while voice callouts are on (<see cref="NexusSettings.Voice"/>). On by default.
    /// </summary>
    public bool SpeakAlerts { get; set; } = true;

    /// <summary>
    /// Look up ship specs and blueprint missions on the Star Citizen Wiki API and commodity prices on UEX Corp (the only outbound
    /// requests OrbitOS makes besides the trade log, see <see cref="UexTradeLog"/>, Discord, see <see cref="Discord"/>, and the update check). Specs load when
    /// you board a ship; prices only when asked. Only static identifiers leave the PC: the ship's class name
    /// for specs, the blueprint names the player searches for and chooses, the ids of the blueprint picked for crafting, its item and its materials, nothing at all for prices (every price is fetched and filtered here). Never a position,
    /// balance or handle.
    /// </summary>
    /// <remarks>
    /// Off by default (Star Citizen Developer Terms: telemetry stays on the player's device unless the player
    /// enables a transfer). Saved under a new key, <c>CommunityDataOptIn</c>: the old <c>UseCommunityData</c>
    /// key defaulted to on and was written whether or not the player ever chose, so it cannot be told apart
    /// from a real choice and is ignored. Everyone starts off and turns it on in Settings.
    /// </remarks>
    [JsonPropertyName("CommunityDataOptIn")]
    public bool UseCommunityData { get; set; }

    /// <summary>
    /// Show a hint on the combat console when one shield face is falling while another is much stronger ("turn to
    /// put Right toward the attacker"). Off by default: combat moves fast, and the hint is a manoeuvre suggestion
    /// only, because the telemetry does not report how shield power is spread across the faces.
    /// </summary>
    public bool ShieldAdvice { get; set; }

    /// <summary>Plan trade routes only between places in an armistice zone. Off by default.</summary>
    public bool TradeArmisticeOnly { get; set; }

    /// <summary>The blueprints the player chose on the Blueprints card, in the order they were added.</summary>
    public List<WantedBlueprint> WantedBlueprints { get => _wantedBlueprints; set => _wantedBlueprints = value ?? new(); }
    private List<WantedBlueprint> _wantedBlueprints = new();

    /// <summary>The blueprint the player picked on the Crafting card.</summary>
    public CraftingChoice Crafting { get => _crafting; set => _crafting = value ?? new(); }
    private CraftingChoice _crafting = new();

    /// <summary>
    /// The blueprints the player has, from Game.log, the fabricator reader and by hand. Stays on this PC.
    /// </summary>
    public List<OwnedBlueprint> OwnedBlueprints { get => _ownedBlueprints; set => _ownedBlueprints = value ?? new(); }
    private List<OwnedBlueprint> _ownedBlueprints = new();

    /// <summary>The game's saved logs up to this time have been searched for received blueprints. Null: none yet.</summary>
    public DateTimeOffset? SavedLogsReadUpTo { get; set; }

    /// <summary>
    /// The refinery orders the player marked as collected, the last ones only. Game.log doesn't say that an order was
    /// collected, and is read from its beginning when OrbitOS starts. Stays on this PC.
    /// </summary>
    public List<RefineryOrder> CollectedRefineryOrders { get => _collectedRefineryOrders; set => _collectedRefineryOrders = value ?? new(); }
    private List<RefineryOrder> _collectedRefineryOrders = new();

    /// <summary>
    /// Look at the game's window for the fabricator, and offer to add the blueprint selected there to
    /// <see cref="OwnedBlueprints"/>. Off by default, because it means watching the screen. Pictures stay in memory.
    /// </summary>
    public bool WatchFabricatorScreen { get; set; }

    /// <summary>Look at the game's window for the mobiGlas reputation page, and keep the ranks on it in <see cref="Reputation"/>. Off by default, as above.</summary>
    public bool ReadReputationScreen { get; set; }

    /// <summary>Look for the signature on the scanner while scanning or mining, and say which ore it is. Off by default, as above.</summary>
    public bool ReadScannerSignature { get; set; }

    /// <summary>Look at the game's window for a refinery's terminal, and keep the jobs on it in <see cref="RefineryJobs"/>. Off by default, as above.</summary>
    public bool ReadRefineryScreen { get; set; }

    /// <summary>Look at the game's window for the mobiGlas contracts page, and show what the contracts on it pay. Off by default, as above.</summary>
    public bool ReadContractScreen { get; set; }

    /// <summary>Read how full the depot is off the salvage view while salvaging.</summary>
    public bool ReadSalvageDepot { get; set; }

    /// <summary>The player's ranks, as last read off the reputation page. Stays on this PC.</summary>
    public List<SavedStanding> Reputation { get => _reputation; set => _reputation = value ?? new(); }
    private List<SavedStanding> _reputation = new();

    /// <summary>The player's refinery jobs, as last read off a refinery's terminal. Stays on this PC.</summary>
    public List<SavedRefineryJob> RefineryJobs { get => _refineryJobs; set => _refineryJobs = value ?? new(); }
    private List<SavedRefineryJob> _refineryJobs = new();

    /// <summary>
    /// Whether the first-run prompt about online lookups (<see cref="UseCommunityData"/>) has been answered.
    /// Closing the prompt leaves it unanswered, so it is asked again on the next launch.
    /// </summary>
    public bool CommunityDataPrompted { get; set; }

    /// <summary>Sending the player's commodity trades to their own UEX trade log: off by default.</summary>
    public UexTradeLogSettings UexTradeLog { get => _uexTradeLog; set => _uexTradeLog = value ?? new(); }
    private UexTradeLogSettings _uexTradeLog = new();

    /// <summary>Discord Rich Presence: off by default, with its own privacy choices.</summary>
    public OrbitOSDiscordSettings Discord { get => _discord; set => _discord = value ?? new(); }
    private OrbitOSDiscordSettings _discord = new();

    /// <summary>
    /// Activities that do NOT switch the dashboard tab when the player starts them: any of "ship", "foot", "combat",
    /// "mining", "salvage", "scan". Empty (the default): every activity switches, as long as an activity tab is shown.
    /// </summary>
    public List<string> TabFollowOff { get; set; } = new();

    /// <summary>
    /// Seconds an activity must last before the dashboard switches to its tab (0: at once), so a quick hop into
    /// a turret or out of the seat does not flip tabs back and forth.
    /// </summary>
    public int TabFollowDelaySeconds { get; set; }

    /// <summary>
    /// Add ping and server FPS to the overlay HUD. Needs Game Telemetry Debug Info on in the game; the row
    /// is left out while the game sends no debug statistics. Off by default.
    /// </summary>
    public bool OverlayShowsNetwork { get; set; }

    /// <summary>
    /// Show the Action pad card, whose buttons press game actions (lights, gear, doors...) through the game's
    /// TriggerGameAction RPC, only when the player clicks one. Off by default. The game also needs
    /// Game Telemetry Actions on in Options &gt; Comms, FOIP, VR &amp; Head Tracking (off there by default too).
    /// </summary>
    public bool GameActionsEnabled { get; set; }

    /// <summary>The game action ids the player put on the Action pad, in button order.</summary>
    public List<string> ActionPad { get; set; } = new();

    /// <summary>
    /// Save an instant replay (NVIDIA's or the Xbox Game Bar's, whichever is on) when the player is downed or
    /// killed. Off by default. The recorder makes the clip and keeps it on this PC.
    /// </summary>
    public bool SaveReplayOnDeath { get; set; }

    /// <summary>Save an instant replay when the player destroys a ship another player owns. Off by default.</summary>
    public bool SaveReplayOnShipKill { get; set; }

    /// <summary>Save an instant replay when the player's CrimeStat goes up. Off by default.</summary>
    public bool SaveReplayOnCrimeStat { get; set; }

    /// <summary>
    /// The dashboard's workspaces and card arrangement. Empty until first changed (the default tabs are used).
    /// </summary>
    public DashboardSettings Dashboard { get; set; } = new();

    /// <summary>
    /// Ids of the built-in tabs this install has already been given. A saved layout keeps its own tabs, so a
    /// built-in tab added in a later version (or missing from a layout imported from EDNexus) is added once;
    /// a tab the player then deletes stays deleted.
    /// </summary>
    public List<string> OfferedDefaultTabs { get; set; } = new();

    /// <summary>
    /// Ids of the cards added to a built-in tab after that tab first shipped, that this install has already been
    /// given (see <see cref="OfferedDefaultTabs"/>): a card the player then removes stays removed.
    /// </summary>
    public List<string> OfferedDefaultCards { get; set; } = new();

    /// <summary>
    /// When the Star Citizen settings were imported from EDNexus on the first run (#408); null: never. Once set,
    /// the import never runs again (see <see cref="EdNexusSettingsImporter"/>).
    /// </summary>
    public DateTimeOffset? ImportedFromEDNexus { get; set; }
}

/// <summary>What to make on the Crafting card.</summary>
public sealed class CraftingChoice
{
    /// <summary>The Star Citizen Wiki's id for the blueprint; "" when none is picked.</summary>
    public string BlueprintId { get => _blueprintId; set => _blueprintId = value ?? ""; }
    private string _blueprintId = "";

    /// <summary>The name of the item it makes.</summary>
    public string Name { get => _name; set => _name = value ?? ""; }
    private string _name = "";

    /// <summary>How many to make.</summary>
    public int Quantity { get; set; } = 1;
}

/// <summary>A blueprint the player is after.</summary>
public sealed class WantedBlueprint
{
    /// <summary>The name of the item it makes, as the Star Citizen Wiki and Game.log write it.</summary>
    public string Name { get; set; } = "";

    /// <summary>The player has it: ticked by hand, or Game.log reported it received.</summary>
    public bool Have { get; set; }
}

/// <summary>The player's rank on one ladder of a faction, when it was last read.</summary>
public sealed class SavedStanding
{
    /// <summary>The faction.</summary>
    public string Faction { get; set; } = "";

    /// <summary>The ladder, e.g. "Bounty Hunting", or "Standing" for a faction's general one.</summary>
    public string Section { get; set; } = "";

    /// <summary>The rank.</summary>
    public string Rank { get; set; } = "";

    /// <summary>How far through that rank, 0 to 1.</summary>
    public double Progress { get; set; }

    /// <summary>The rank after it. Null: this is the top.</summary>
    public string? Next { get; set; }

    /// <summary>The points the rank starts at. Null: not known.</summary>
    public int? RankAt { get; set; }

    /// <summary>The points the next one starts at. Null: not known.</summary>
    public int? NextAt { get; set; }

    /// <summary>When it was read.</summary>
    public DateTimeOffset ReadAt { get; set; }
}

/// <summary>A refinery job the player started.</summary>
public sealed class SavedRefineryJob
{
    /// <summary>The station.</summary>
    public string Station { get; set; } = "";

    /// <summary>What it makes; "" when that could not be read.</summary>
    public string Materials { get; set; } = "";

    /// <summary>When it is done.</summary>
    public DateTimeOffset DoneAt { get; set; }

    /// <summary>The player has been told that it is done.</summary>
    public bool Announced { get; set; }
}

/// <summary>A blueprint the player has, or had on the list.</summary>
public sealed class OwnedBlueprint
{
    /// <summary>The name of the item it makes.</summary>
    public string Name { get; set; } = "";

    /// <summary>When the player took it off the list, so that an older line in Game.log does not put it back. Null: it is on the list.</summary>
    public DateTimeOffset? RemovedAt { get; set; }
}

/// <summary>A finished refinery order, as Game.log reported it.</summary>
/// <param name="At">When the game said so.</param>
/// <param name="Text">What the game wrote.</param>
public sealed record RefineryOrder(DateTimeOffset At, string Text)
{
    /// <summary>The time and the text, as the Mining card shows them.</summary>
    [JsonIgnore] public string Line => $"{At.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture)}  {Text}";
}

/// <summary>
/// Showing Star Citizen activity on Discord Rich Presence. Off by default (Star Citizen Developer Terms: telemetry
/// stays on the player's device unless the player enables a transfer); see <c>ScDiscordPresenceMapper</c> for what
/// each choice shares.
/// </summary>
public sealed class OrbitOSDiscordSettings : IJsonOnDeserialized
{
    /// <summary>Show Star Citizen activity on Discord. Off by default.</summary>
    public bool Enabled { get; set; }

    /// <summary>How exactly to say where the player is. <see cref="DiscordLocationDetail.Off"/> by default.</summary>
    public DiscordLocationDetail LocationDetail { get => _locationDetail ?? DiscordLocationDetail.Off; set => _locationDetail = value; }
    private DiscordLocationDetail? _locationDetail;

    /// <summary>Include the RSI handle (as a profile link) and the vehicle's own name. Off by default.</summary>
    public bool ShowHandle { get; set; }

    /// <summary>
    /// A Discord application (Client) ID to register the presence under instead of the built-in one, e.g. for local
    /// testing. Null or blank: the built-in one.
    /// </summary>
    public string? ApplicationId { get; set; }

    /// <summary>The all-or-nothing choice <see cref="LocationDetail"/> replaced (#42). Read from an older file, never written.</summary>
    [JsonInclude, JsonPropertyName("ShowLocation"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    internal bool? LegacyShowLocation { get; private set; }

    /// <summary>
    /// A file without a <see cref="LocationDetail"/> is from before #42. Both choices started ticked then, so they say
    /// what the player wants only if Discord was on: those players keep what they show, everyone else starts with neither.
    /// </summary>
    void IJsonOnDeserialized.OnDeserialized()
    {
        if (_locationDetail is null)
        {
            LocationDetail = Enabled && LegacyShowLocation == true ? DiscordLocationDetail.ExactPlace : DiscordLocationDetail.Off;
            ShowHandle = Enabled && ShowHandle;
        }
        LegacyShowLocation = null;
    }
}

/// <summary>
/// How exactly the Discord presence says where the player is, from least to most: a lower one never shows anything a
/// higher one hides. Saved in the settings file as its number: don't renumber.
/// </summary>
[JsonConverter(typeof(DiscordLocationDetailConverter))]
public enum DiscordLocationDetail
{
    /// <summary>No place at all: "Docked", "Flying around".</summary>
    Off = 0,

    /// <summary>The star system: "Docked in Nyx".</summary>
    StarSystem = 1,

    /// <summary>The planet, or whatever else the game puts directly under the star system: "Docked at Delamar".</summary>
    Planet = 2,

    /// <summary>The most specific place the game names, the jurisdiction and the quantum destination: "Docked in Levski".</summary>
    ExactPlace = 3,
}

/// <summary>Reads anything that is not one of the saved numbers as <see cref="DiscordLocationDetail.Off"/>, so a damaged value neither shares a place nor costs the player the rest of the file.</summary>
internal sealed class DiscordLocationDetailConverter : JsonConverter<DiscordLocationDetail>
{
    /// <inheritdoc />
    public override bool HandleNull => true;

    /// <inheritdoc />
    public override DiscordLocationDetail Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var json = JsonDocument.ParseValue(ref reader);
        return json.RootElement.ValueKind == JsonValueKind.Number && json.RootElement.TryGetInt32(out var n)
               && Enum.IsDefined((DiscordLocationDetail)n)
            ? (DiscordLocationDetail)n
            : DiscordLocationDetail.Off;
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, DiscordLocationDetail value, JsonSerializerOptions options)
        => writer.WriteNumberValue((int)value);
}

/// <summary>
/// Sending each commodity trade (commodity, terminal, buy or sell, SCU and price) to the player's own trade log on UEX
/// Corp. Off by default (Star Citizen Developer Terms: Game.log data stays on the player's device unless the player
/// enables a transfer), and separate from the online lookups, which send nothing about the player.
/// </summary>
public sealed class UexTradeLogSettings
{
    /// <summary>Send trades to UEX. Off by default.</summary>
    public bool Enabled { get; set; }

    /// <summary>Send them marked as tests (<c>is_production: 0</c>). On until the player turns it off.</summary>
    public bool TestMode { get; set; } = true;

    /// <summary>The bearer token of a UEX app the player created. In memory only, as <see cref="OrbitOSSettings.TelemetryPassphrase"/>. Null: none.</summary>
    [JsonIgnore]
    public string? AppToken { get; set; }

    /// <summary>The secret key from the player's UEX profile. In memory only, as <see cref="OrbitOSSettings.TelemetryPassphrase"/>. Null: none.</summary>
    [JsonIgnore]
    public string? SecretKey { get; set; }

    /// <summary>A key may be stored, but the credential store did not give it. Never say "add your keys" then.</summary>
    [JsonIgnore]
    public bool KeysUnreadable => AppTokenUnreadable || SecretKeyUnreadable;

    internal bool AppTokenUnreadable, SecretKeyUnreadable;

    /// <summary>See <see cref="OrbitOSSettings.PassphraseInFile"/>.</summary>
    [JsonInclude, JsonPropertyName(nameof(AppToken)), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    internal string? AppTokenInFile { get; set; }

    /// <summary>See <see cref="OrbitOSSettings.PassphraseInFile"/>.</summary>
    [JsonInclude, JsonPropertyName(nameof(SecretKey)), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    internal string? SecretKeyInFile { get; set; }

    /// <summary>Both keys are filled in.</summary>
    [JsonIgnore]
    public bool HasKeys => !string.IsNullOrWhiteSpace(AppToken) && !string.IsNullOrWhiteSpace(SecretKey);
}
