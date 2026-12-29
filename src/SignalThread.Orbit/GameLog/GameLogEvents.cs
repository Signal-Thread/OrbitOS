namespace SignalThread.Orbit.GameLog;

/// <summary>Base of every event recognised in Game.log. <see cref="Timestamp"/> is the game's own UTC clock.</summary>
/// <param name="Timestamp">When the game logged it (UTC).</param>
public abstract record GameLogEvent(DateTimeOffset Timestamp);

// ---------------------------------------------------------------- session / client

/// <summary>A new Game.log began (the game rewrites the file on every launch).</summary>
public sealed record LogStarted(DateTimeOffset Timestamp) : GameLogEvent(Timestamp);

/// <summary>The client's build, from <c>FileVersion:</c> (e.g. <c>5.0.0.12345</c>).</summary>
/// <param name="Timestamp">When the game logged it (UTC).</param>
/// <param name="Version">The build number.</param>
public sealed record GameVersionDetected(DateTimeOffset Timestamp, string Version) : GameLogEvent(Timestamp);

/// <summary>The release channel the executable runs from (LIVE, PTU, EPTU, TECH-PREVIEW, HOTFIX).</summary>
/// <param name="Timestamp">When the game logged it (UTC).</param>
/// <param name="Channel">The channel name, upper case.</param>
public sealed record ChannelDetected(DateTimeOffset Timestamp, string Channel) : GameLogEvent(Timestamp);

/// <summary>The player signed in. <paramref name="Handle"/> is the RSI handle.</summary>
/// <param name="Timestamp">When the game logged it (UTC).</param>
/// <param name="Handle">The RSI handle.</param>
public sealed record PlayerLoggedIn(DateTimeOffset Timestamp, string Handle) : GameLogEvent(Timestamp);

/// <summary>Matchmaking placed the client on a shard (server instance). Only the shard id is kept, never the address.</summary>
/// <param name="Timestamp">When the game logged it (UTC).</param>
/// <param name="Shard">The shard id; see <see cref="ScNames.ShardRegion"/> for its region.</param>
public sealed record JoinedShard(DateTimeOffset Timestamp, string Shard) : GameLogEvent(Timestamp);

/// <summary>The persistent universe finished loading for the client.</summary>
public sealed record EnteredUniverse(DateTimeOffset Timestamp) : GameLogEvent(Timestamp);

/// <summary>The player's character spawned.</summary>
public sealed record PlayerSpawned(DateTimeOffset Timestamp) : GameLogEvent(Timestamp);

/// <summary>The client disconnected from the server (<paramref name="Cause"/> is CIG's numeric code).</summary>
/// <param name="Timestamp">When the game logged it (UTC).</param>
/// <param name="Cause">CIG's numeric code.</param>
/// <param name="Reason">The reason text the game logged.</param>
public sealed record Disconnected(DateTimeOffset Timestamp, string Cause, string Reason) : GameLogEvent(Timestamp);

/// <summary>The game started its local gRPC telemetry service at <paramref name="Address"/> (e.g. <c>127.0.0.1:2942</c>).</summary>
/// <param name="Timestamp">When the game logged it (UTC).</param>
/// <param name="Address">Host and port, as logged.</param>
public sealed record TelemetryServiceListening(DateTimeOffset Timestamp, string Address) : GameLogEvent(Timestamp);

/// <summary>The game is closing.</summary>
/// <param name="Timestamp">When the game logged it (UTC).</param>
/// <param name="Reason">The reason text the game logged.</param>
public sealed record GameQuit(DateTimeOffset Timestamp, string Reason) : GameLogEvent(Timestamp);

// ---------------------------------------------------------------- location / travel

/// <summary>
/// The client asked for the inventory at a location, which it does when the player arrives somewhere
/// with a local inventory (stations, outposts, cities). <paramref name="Location"/> is the internal code,
/// e.g. <c>RR_P3_LEO</c>; see <see cref="ScNames.Location"/>.
/// </summary>
/// <param name="Timestamp">When the game logged it (UTC).</param>
/// <param name="Location">The internal location code.</param>
public sealed record LocationChanged(DateTimeOffset Timestamp, string Location) : GameLogEvent(Timestamp);

/// <summary>A quantum travel destination was selected (or a fuel estimate asked for it).</summary>
/// <param name="Timestamp">When the game logged it (UTC).</param>
/// <param name="Destination">The destination as logged.</param>
/// <param name="Ship">The ship class, when the line named one.</param>
public sealed record QuantumTargetSelected(DateTimeOffset Timestamp, string Destination, string? Ship) : GameLogEvent(Timestamp);

/// <summary>The quantum drive arrived at its final destination.</summary>
/// <param name="Timestamp">When the game logged it (UTC).</param>
/// <param name="Ship">The ship class, when the line named one.</param>
public sealed record QuantumArrived(DateTimeOffset Timestamp, string? Ship) : GameLogEvent(Timestamp);

/// <summary>The player took (<paramref name="Boarded"/> true) or released the controls of a ship. <paramref name="Ship"/> is the class, e.g. <c>DRAK_Cutlass_Black</c>.</summary>
/// <param name="Timestamp">When the game logged it (UTC).</param>
/// <param name="Ship">The ship class; see <see cref="ScNames.Ship"/> for a readable name.</param>
/// <param name="Boarded">True when the player took the controls, false when they released them.</param>
public sealed record ShipControlChanged(DateTimeOffset Timestamp, string Ship, bool Boarded) : GameLogEvent(Timestamp);

/// <summary>Entered (true) or left an armistice zone.</summary>
/// <param name="Timestamp">When the game logged it (UTC).</param>
/// <param name="Inside">True on entering, false on leaving.</param>
public sealed record ArmisticeChanged(DateTimeOffset Timestamp, bool Inside) : GameLogEvent(Timestamp);

/// <summary>Entered a jurisdiction (e.g. "Rough &amp; Ready", "Ungoverned", "Hurston Dynamics").</summary>
/// <param name="Timestamp">When the game logged it (UTC).</param>
/// <param name="Jurisdiction">The jurisdiction's name.</param>
public sealed record JurisdictionEntered(DateTimeOffset Timestamp, string Jurisdiction) : GameLogEvent(Timestamp);

/// <summary>Entered (true) or left monitored space (comm-array coverage).</summary>
/// <param name="Timestamp">When the game logged it (UTC).</param>
/// <param name="Inside">True on entering, false on leaving.</param>
public sealed record MonitoredSpaceChanged(DateTimeOffset Timestamp, bool Inside) : GameLogEvent(Timestamp);

/// <summary>Entered (true) or left private property.</summary>
/// <param name="Timestamp">When the game logged it (UTC).</param>
/// <param name="Inside">True on entering, false on leaving.</param>
public sealed record PrivatePropertyChanged(DateTimeOffset Timestamp, bool Inside) : GameLogEvent(Timestamp);

// ---------------------------------------------------------------- contracts

/// <summary>What happened to a contract, from the HUD notification.</summary>
public enum ContractChange
{
    /// <summary>A contract was offered to the player.</summary>
    Offered,
    /// <summary>A party member shared a contract.</summary>
    Shared,
    /// <summary>The player accepted the contract.</summary>
    Accepted,
    /// <summary>The contract was completed.</summary>
    Completed,
    /// <summary>The contract failed.</summary>
    Failed,
    /// <summary>The player abandoned the contract.</summary>
    Abandoned,
    /// <summary>The contract was withdrawn before it was finished.</summary>
    Withdrawn,
}

/// <summary>A contract notification. <paramref name="MissionId"/> is set when the notification carried one.</summary>
/// <param name="Timestamp">When the game logged it (UTC).</param>
/// <param name="Change">What happened to the contract.</param>
/// <param name="Title">The contract's title, without trailing reward tags such as <c>[250 Rep]</c>.</param>
/// <param name="MissionId">The mission id, or null when the notification carried none.</param>
public sealed record ContractUpdated(DateTimeOffset Timestamp, ContractChange Change, string Title, string? MissionId) : GameLogEvent(Timestamp);

/// <summary>A contract objective was added (<paramref name="Completed"/> false) or completed.</summary>
/// <param name="Timestamp">When the game logged it (UTC).</param>
/// <param name="Objective">The objective's text.</param>
/// <param name="Completed">True when it was completed, false when it was added.</param>
public sealed record ObjectiveUpdated(DateTimeOffset Timestamp, string Objective, bool Completed) : GameLogEvent(Timestamp);

/// <summary>The server ended a mission for the player (<paramref name="CompletionType"/>: Complete, Fail, Abandon, ...).</summary>
/// <param name="Timestamp">When the game logged it (UTC).</param>
/// <param name="MissionId">The mission id.</param>
/// <param name="CompletionType">How it ended, as logged.</param>
public sealed record MissionEnded(DateTimeOffset Timestamp, string MissionId, string CompletionType) : GameLogEvent(Timestamp);

/// <summary>A blueprint was received (crafting).</summary>
/// <param name="Timestamp">When the game logged it (UTC).</param>
/// <param name="Blueprint">The blueprint's name.</param>
public sealed record BlueprintReceived(DateTimeOffset Timestamp, string Blueprint) : GameLogEvent(Timestamp);

// ---------------------------------------------------------------- money / shops

/// <summary>Another player sent aUEC to this player.</summary>
/// <param name="Timestamp">When the game logged it (UTC).</param>
/// <param name="From">The sender's name.</param>
/// <param name="Amount">The amount, in aUEC.</param>
public sealed record FundsReceived(DateTimeOffset Timestamp, string From, long Amount) : GameLogEvent(Timestamp);

/// <summary>A purchase was requested at a shop kiosk. Whether it went through arrives as <see cref="ShopResult"/>.</summary>
/// <param name="Timestamp">When the game logged it (UTC).</param>
/// <param name="Shop">The shop's internal name.</param>
/// <param name="Item">The item's internal name.</param>
/// <param name="Quantity">How many were asked for.</param>
/// <param name="Price">The price the kiosk logged.</param>
public sealed record ShopPurchaseRequested(DateTimeOffset Timestamp, string Shop, string Item, int Quantity, decimal Price) : GameLogEvent(Timestamp);

/// <summary>The shop's answer to the last request (<paramref name="Success"/>; <paramref name="Kind"/> is Buying or Selling).</summary>
/// <param name="Timestamp">When the game logged it (UTC).</param>
/// <param name="Shop">The shop's internal name.</param>
/// <param name="Success">Whether the transaction went through.</param>
/// <param name="Kind">Buying or Selling.</param>
public sealed record ShopResult(DateTimeOffset Timestamp, string Shop, bool Success, string Kind) : GameLogEvent(Timestamp);

/// <summary>
/// A commodity trade was requested at a commodity terminal. The log never says whether it went through; only the balance does.
/// </summary>
/// <param name="Timestamp">When the game logged it (UTC).</param>
/// <param name="Shop">The terminal's internal shop name.</param>
/// <param name="Selling">True for a sale, false for a purchase.</param>
/// <param name="Total">The price of the whole trade in aUEC, always positive.</param>
public sealed record CommodityTradeRequested(DateTimeOffset Timestamp, string Shop, bool Selling, decimal Total) : GameLogEvent(Timestamp)
{
    /// <summary>The game's id for the commodity, or null when the log gave none.</summary>
    public Guid? ResourceGuid { get; init; }

    /// <summary>How much is traded, in SCU, or null when the log gave none.</summary>
    public decimal? Scu { get; init; }

    /// <summary>
    /// True when the trade is one size of box and the boxes add up to <see cref="Scu"/>: the two ways the log states
    /// the amount agree. False means the amount is worth checking.
    /// </summary>
    public bool ScuMatchesBoxes { get; init; }
}

// ---------------------------------------------------------------- crime / health / combat

/// <summary>A crime was committed (e.g. "Trespassing").</summary>
/// <param name="Timestamp">When the game logged it (UTC).</param>
/// <param name="Crime">The crime's name.</param>
public sealed record CrimeCommitted(DateTimeOffset Timestamp, string Crime) : GameLogEvent(Timestamp);

/// <summary>
/// Another player committed a crime against the player, e.g. "Homicide". Only where the law records it: a death
/// it does not see (no jurisdiction, an NPC, an accident) has no such event. See also <see cref="PlayerDied.Killer"/>.
/// </summary>
/// <param name="Timestamp">When the game logged it (UTC).</param>
/// <param name="Attacker">The handle of the player who did it.</param>
/// <param name="Crime">The crime as the game names it, e.g. "Homicide".</param>
public sealed record CrimeAgainstPlayer(DateTimeOffset Timestamp, string Attacker, string Crime) : GameLogEvent(Timestamp)
{
    /// <summary>The crime was killing the player (Homicide, Negligent Homicide, Murder).</summary>
    public bool IsKilling => Crime.Contains("Homicide", StringComparison.OrdinalIgnoreCase)
        || Crime.Contains("Murder", StringComparison.OrdinalIgnoreCase);
}

/// <summary>The CrimeStat rating changed (+1 increased, -1 decreased, 0 cleared).</summary>
/// <param name="Timestamp">When the game logged it (UTC).</param>
/// <param name="Direction">+1 increased, -1 decreased, 0 cleared.</param>
public sealed record CrimeStatChanged(DateTimeOffset Timestamp, int Direction) : GameLogEvent(Timestamp);

/// <summary>An injury was detected. <paramref name="Severity"/> is Minor/Moderate/Severe, <paramref name="Tier"/> the medical tier needed.</summary>
/// <param name="Timestamp">When the game logged it (UTC).</param>
/// <param name="Severity">Minor, Moderate or Severe.</param>
/// <param name="BodyPart">The injured body part.</param>
/// <param name="Tier">The medical tier needed to treat it, when the notification says.</param>
public sealed record InjuryDetected(DateTimeOffset Timestamp, string Severity, string BodyPart, int? Tier) : GameLogEvent(Timestamp);

/// <summary>A med bed treated the player.</summary>
/// <param name="Timestamp">When the game logged it (UTC).</param>
/// <param name="Vehicle">The vehicle the med bed is in, when the line names one.</param>
public sealed record MedBedHealed(DateTimeOffset Timestamp, string? Vehicle) : GameLogEvent(Timestamp);

/// <summary>The player's character died. <paramref name="Zone"/> is where, when the line says.</summary>
/// <param name="Timestamp">When the game logged it (UTC).</param>
/// <param name="Actor">The character's name.</param>
/// <param name="Zone">The zone it happened in, when the line names one.</param>
public sealed record PlayerDied(DateTimeOffset Timestamp, string Actor, string? Zone) : GameLogEvent(Timestamp)
{
    /// <summary>
    /// Who or what destroyed the vehicle the player died in: a player's handle, or an entity such as
    /// <c>AIModule_Unmanned_PU_SecurityNetwork_1000000000001</c>. Null on foot, when the log names nobody, for the
    /// player's own doing, and after a collision with an object.
    /// </summary>
    public string? Killer { get; init; }

    /// <summary><see cref="Killer"/> is a player's handle, not an entity name.</summary>
    public bool KilledByPlayer { get; init; }
}

/// <summary>
/// A vehicle was destroyed, by anyone in the area. The log does not say whether someone was aboard.
/// </summary>
/// <param name="Timestamp">When the game logged it (UTC).</param>
/// <param name="VehicleId">The vehicle's entity id.</param>
/// <param name="OwnerId">The owning player's id, or null for a vehicle no player owns (NPCs).</param>
/// <param name="Killer">Who or what did it: a player's handle or an entity name. Null when the log names nobody.</param>
/// <param name="KillerId">The killer's id. The same as <paramref name="OwnerId"/> when players destroy their own.</param>
public sealed record VehicleDestroyed(DateTimeOffset Timestamp, string VehicleId, string? OwnerId, string? Killer, string? KillerId)
    : GameLogEvent(Timestamp);

// ---------------------------------------------------------------- social

/// <summary>What happened to the player's own party membership.</summary>
public enum PartyChange
{
    /// <summary>The player created a party. The log does not say who else is in it.</summary>
    Created,
    /// <summary>The player joined someone else's party.</summary>
    Joined,
    /// <summary>The player left the party.</summary>
    Left,
    /// <summary>The party was disbanded.</summary>
    Disbanded,
}

/// <summary>The player created, joined or left a party, or it was disbanded.</summary>
/// <param name="Timestamp">When the game logged it (UTC).</param>
/// <param name="Change">What happened.</param>
public sealed record PartyChanged(DateTimeOffset Timestamp, PartyChange Change) : GameLogEvent(Timestamp);

/// <summary>Someone invited the player to their party.</summary>
/// <param name="Timestamp">When the game logged it (UTC).</param>
/// <param name="From">The inviting player's name.</param>
public sealed record PartyInviteReceived(DateTimeOffset Timestamp, string From) : GameLogEvent(Timestamp);

/// <summary>
/// The game loaded a party member's marker. It does so for the player too, and again after a restart, so it shows a
/// party that began before this log. A marker is unloaded during a party as well, so that says nothing about leaving.
/// </summary>
/// <param name="Timestamp">When the game logged it (UTC).</param>
/// <param name="PlayerId">The marked player's id.</param>
/// <param name="IsSelf">True for the player's own marker; null when the log has not given the player's id.</param>
public sealed record PartyMarkerSeen(DateTimeOffset Timestamp, string PlayerId, bool? IsSelf) : GameLogEvent(Timestamp);

/// <summary>Another player joined (true) or left the player's party.</summary>
/// <param name="Timestamp">When the game logged it (UTC).</param>
/// <param name="Member">The party member's name.</param>
/// <param name="Connected">True when they joined, false when they left.</param>
public sealed record PartyMemberChanged(DateTimeOffset Timestamp, string Member, bool Connected) : GameLogEvent(Timestamp);

/// <summary>Any other HUD notification, verbatim (markup stripped), so nothing the game says is lost.</summary>
/// <param name="Timestamp">When the game logged it (UTC).</param>
/// <param name="Text">The notification's text, without markup.</param>
/// <param name="MissionId">The mission id, or null when the notification carried none.</param>
public sealed record HudNotification(DateTimeOffset Timestamp, string Text, string? MissionId) : GameLogEvent(Timestamp);
