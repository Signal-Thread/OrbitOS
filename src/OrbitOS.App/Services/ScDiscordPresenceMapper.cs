using Nexus.Core;
using Nexus.Core.Discord;
using SignalThread.Orbit.GameLog;
using SignalThread.Orbit.Telemetry;
using OrbitOS.App.Settings;

namespace OrbitOS.App.Services;

/// <summary>The player's Discord privacy choices, as the mapper reads them.</summary>
/// <param name="LocationDetail">How exactly the player's place may be shown; the jurisdiction and quantum destination only at the most exact.</param>
/// <param name="ShowHandle">The RSI handle (profile button) and a vehicle name the player may have chosen may be shown.</param>
public readonly record struct ScPresencePrivacy(DiscordLocationDetail LocationDetail, bool ShowHandle)
{
    /// <summary>Everything the presence can show.</summary>
    public static ScPresencePrivacy Default => new(DiscordLocationDetail.ExactPlace, ShowHandle: true);

    /// <summary>Snapshot the privacy flags from the saved settings.</summary>
    public static ScPresencePrivacy From(OrbitOSDiscordSettings settings) => new(settings.LocationDetail, settings.ShowHandle);
}

/// <summary>
/// Pure translation from the Star Citizen picture (live telemetry plus the Game.log session) to a
/// <see cref="DiscordPresencePayload"/>, honouring the player's Discord privacy choices. Published by
/// <see cref="PresencePublisher"/>.
/// </summary>
/// <remarks>
/// Opt-in: the presence runs only while <see cref="OrbitOSDiscordSettings.Enabled"/> is on (off by default),
/// because Discord shares it beyond this PC and the Star Citizen Developer Terms keep telemetry on the device
/// unless the player enables a transfer.
/// Privacy:
/// <list type="bullet">
/// <item><see cref="ScPresencePrivacy.LocationDetail"/>: the place is named no more exactly than chosen, going by depth
/// in telemetry's hierarchy, which does not say what each entry is. The jurisdiction and the quantum destination have no
/// depth, so they need <see cref="DiscordLocationDetail.ExactPlace"/>.</item>
/// <item>The log's last location is never used: it is where an inventory was last opened, so it goes stale.</item>
/// <item><see cref="ScPresencePrivacy.ShowHandle"/> off: no RSI handle (no profile button) and no vehicle name
/// that may have been chosen by the player (the class-derived name is used instead, or no name when there is none).</item>
/// <item>The aUEC balance is never shown.</item>
/// </list>
/// Party members are only ever counted, never named: their handles are other people's.
/// </remarks>
public static class ScDiscordPresenceMapper
{
    /// <summary>
    /// OrbitOS's own Discord application, which gives the activity its name on Discord. Its images only show once
    /// the files in <c>assets/discord/orbitos</c> are uploaded to it; the presence works without them.
    /// </summary>
    public const string DefaultApplicationId = "1585894937080365220";

    /// <summary>Large-image tooltip.</summary>
    public const string GameName = "Star Citizen";

    /// <summary>State line in the game world without a vehicle or a party.</summary>
    public const string InTheVerse = "In the 'verse";

    /// <summary>Details line in quantum travel below <see cref="DiscordLocationDetail.ExactPlace"/>.</summary>
    public const string HiddenQuantum = "In quantum travel";

    /// <summary>Details line out of any vehicle; the place may follow, as in the three below.</summary>
    public const string OnFoot = "On foot";

    /// <summary>
    /// Details line in a vehicle resting on a surface in an armistice zone. The game has no "docked" of its own, and
    /// stations and landing zones are armistice zones.
    /// </summary>
    public const string Docked = "Docked";

    /// <summary>Details line in a vehicle resting on a surface anywhere else.</summary>
    public const string Landed = "Landed";

    /// <summary>Details line in any other vehicle.</summary>
    public const string FlyingAround = "Flying around";

    /// <summary>Details line in the game's front end.</summary>
    public const string InTheMenu = "In the menu";

    /// <summary>Details line on a loading screen.</summary>
    public const string Loading = "Loading";

    /// <summary>State line in a vehicle none of whose names is known, or may be shown.</summary>
    public const string UnnamedVehicle = "In a vehicle";

    /// <summary>The button every presence carries: where to get OrbitOS.</summary>
    public static readonly DiscordPresenceButton GetOrbitOSButton =
        new("Get OrbitOS", $"https://github.com/{OrbitOSApp.Identity.Repository}/releases");

    // An art asset of the application above.
    private const string LargeImageKey = "orbitos_logo";
    private const string RsiCitizenUrl = "https://robertsspaceindustries.com/citizens/";

    /// <summary>The application id to connect with: the player's override when set, else <see cref="DefaultApplicationId"/>.</summary>
    public static string ResolveApplicationId(string? configured)
        => configured?.Trim() is { Length: > 0 } id ? id : DefaultApplicationId;

    /// <summary>Builds the presence, or returns null when there is no live game to show.</summary>
    /// <param name="telemetry">
    /// The latest telemetry snapshot while the telemetry stream is live, else null. A snapshot with no
    /// frames counts as no telemetry.
    /// </param>
    /// <param name="session">The Game.log session, or null when there is no log.</param>
    /// <param name="privacy">The player's Discord privacy choices.</param>
    /// <returns>
    /// Null unless telemetry is live or the log says the player is in the universe, so a stale log from
    /// a game that has since closed never shows as "playing".
    /// </returns>
    public static DiscordPresencePayload? Map(
        ScTelemetrySnapshot? telemetry, StarCitizenSession? session, ScPresencePrivacy privacy)
    {
        var live = telemetry is { Frames: > 0 };
        var inUniverse = session?.InUniverse == true;
        if (!live && !inUniverse) return null;

        // Out of the world, the last ship and place are leftovers.
        var world = !live || telemetry!.Game is not { IsLoadingOrMenu: true };
        var vehicle = live && world ? telemetry!.Vehicle : null;
        var actor = live ? telemetry!.Actor : null;
        var ship = world ? ShipName(vehicle, session, privacy.ShowHandle) : null;
        var landed = vehicle?.IsLanded == true;
        var flying = ship is not null && !landed;

        string details;
        if (!world)
            details = telemetry!.Game!.State == ScGameState.Loading ? Loading : InTheMenu;
        else if (QuantumDestination(vehicle, session) is { } destination)
            details = privacy.LocationDetail == DiscordLocationDetail.ExactPlace ? $"Quantum to {destination}" : HiddenQuantum;
        else
        {
            var place = Place(actor?.Location, live ? actor?.Location?.Jurisdiction?.Name : session?.Jurisdiction, privacy.LocationDetail);
            var armistice = actor?.Location?.ArmisticeZone ?? session?.InArmistice == true;
            details = flying ? FlyingAround : !landed ? OnFoot : armistice ? Docked : Landed;
            if (place is { } at)
                details += at.Depth switch { 0 => " in ", _ when flying => " ", 1 => " at ", _ => " in " } + at.Name;
        }

        var parts = new List<string>(2);
        if (ship is not null) parts.Add(ship);
        if (PartyText(session) is { } party) parts.Add(party);
        var state = parts.Count > 0 ? string.Join(" · ", parts) : world ? InTheVerse : null;

        var buttons = new List<DiscordPresenceButton> { GetOrbitOSButton };
        if (privacy.ShowHandle && (Text(actor?.PlayerName) ?? Text(session?.Handle)) is { } handle)
            buttons.Add(new DiscordPresenceButton("RSI profile", RsiCitizenUrl + Uri.EscapeDataString(handle)));

        return new DiscordPresencePayload(
            State: state,
            Details: details,
            LargeImageKey: LargeImageKey,
            LargeImageText: GameName,
            SmallImageKey: flying ? "cruising" : null,
            SmallImageText: flying ? "In flight" : null,
            StartedAt: session?.StartedAt,
            Buttons: buttons);
    }

    /// <summary>
    /// The player's party without names, or null when they are not in one. The log can't always say who is in it, so
    /// the number is a minimum and is left out when nobody is known.
    /// </summary>
    internal static string? PartyText(StarCitizenSession? session) => session switch
    {
        { InParty: true, PartyOthers: 0 } => "In a party",
        { InParty: true, PartyOthers: 1 } => "In a party with 1+ other",
        { InParty: true } => $"In a party with {session.PartyOthers}+ others",
        _ => null,
    };

    /// <summary>
    /// The place to name and how deep it is (0 the star system, 1 the planet, more is inside that), or null for none:
    /// the deepest name telemetry has that is not deeper than <paramref name="detail"/> allows.
    /// </summary>
    private static (string Name, int Depth)? Place(ScLocation? location, string? jurisdiction, DiscordLocationDetail detail)
    {
        var deepest = detail switch
        {
            DiscordLocationDetail.StarSystem => 0,
            DiscordLocationDetail.Planet => 1,
            DiscordLocationDetail.ExactPlace => int.MaxValue,
            _ => -1,
        };
        for (var i = Math.Min(deepest, (location?.Hierarchy.Count ?? 0) - 1); i >= 0; i--)
            if (Text(location!.Hierarchy[i].Name) is { } name) return (name, i);
        return detail == DiscordLocationDetail.ExactPlace && Text(jurisdiction) is { } law ? (law, 0) : null;
    }

    /// <summary>
    /// Where quantum travel is headed: the drive's own target when the vehicle reports its quantum drive (set only
    /// while aligning or traveling), else the destination the Game.log says is selected and not yet reached.
    /// </summary>
    private static string? QuantumDestination(ScVehicle? vehicle, StarCitizenSession? session)
        => vehicle?.QuantumTravel is { } qt
            ? Text(qt.Destination?.Name)
            : Text(session?.QuantumDestination) is { } fromLog ? ScNames.Location(fromLog) : null;

    /// <summary>
    /// The vehicle the player is in, or null on foot: telemetry's (live, also as a passenger) first, else the ship the
    /// log says the player is piloting. Telemetry's display name may be one the player chose, so with
    /// <paramref name="showHandle"/> off it is never used, whatever else is missing.
    /// </summary>
    private static string? ShipName(ScVehicle? vehicle, StarCitizenSession? session, bool showHandle)
        => (showHandle ? Text(vehicle?.Name) : null)
           ?? Text(ScNames.Ship(vehicle?.ClassName))
           ?? Text(ScNames.Ship(session?.CurrentShip))
           ?? (vehicle is null ? null : UnnamedVehicle);

    private static string? Text(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
