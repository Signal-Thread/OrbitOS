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

// ---------------------------------------------------------------- crime / health / combat

/// <summary>A crime was committed (e.g. "Trespassing").</summary>
/// <param name="Timestamp">When the game logged it (UTC).</param>
/// <param name="Crime">The crime's name.</param>
public sealed record CrimeCommitted(DateTimeOffset Timestamp, string Crime) : GameLogEvent(Timestamp);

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
public sealed record PlayerDied(DateTimeOffset Timestamp, string Actor, string? Zone) : GameLogEvent(Timestamp);

// ---------------------------------------------------------------- social

/// <summary>A party member connected (true) or disconnected.</summary>
/// <param name="Timestamp">When the game logged it (UTC).</param>
/// <param name="Member">The party member's name.</param>
/// <param name="Connected">True when they connected, false when they disconnected.</param>
public sealed record PartyMemberChanged(DateTimeOffset Timestamp, string Member, bool Connected) : GameLogEvent(Timestamp);

/// <summary>Any other HUD notification, verbatim (markup stripped), so nothing the game says is lost.</summary>
/// <param name="Timestamp">When the game logged it (UTC).</param>
/// <param name="Text">The notification's text, without markup.</param>
/// <param name="MissionId">The mission id, or null when the notification carried none.</param>
public sealed record HudNotification(DateTimeOffset Timestamp, string Text, string? MissionId) : GameLogEvent(Timestamp);
