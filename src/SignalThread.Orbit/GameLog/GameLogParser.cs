using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using SignalThread.Internal;

namespace SignalThread.Orbit.GameLog;

/// <summary>
/// Turns Game.log lines into <see cref="GameLogEvent"/>s. Stateful only to stitch HUD notifications the
/// game writes over several physical lines (<c>Added notification "Party</c> / <c>NovaRider connected.: " [3]</c>),
/// so feed it every line of one file in order. Unknown lines yield nothing; nothing here throws on input.
/// </summary>
public sealed class GameLogParser
{
    private const RegexOptions Opts = RegexOptions.Compiled | RegexOptions.CultureInvariant;

    private static readonly Regex NotifFull = new(@"Added notification ""(?<text>.*?)"" \[\d+\]", Opts | RegexOptions.Singleline);
    private static readonly Regex NotifMission = new(@"MissionId: \[(?<id>[0-9a-fA-F-]{36})\]", Opts);
    private static readonly Regex Markup = new(@"<(/?)EM\d>|<[^>]{1,12}>", Opts);
    private static readonly Regex Handle = new(@"User Login Success - Handle\[(?<h>[^\]]+)\]", Opts);
    private static readonly Regex Nickname = new(@"nickname=""(?<h>[^""]+)""\s+playerGEID=", Opts);
    private static readonly Regex OwnId = new(@"playerGEID=(?<id>\d+)", Opts);
    private static readonly Regex PartyMarker = new(@"^Streamed in party marker id \d+\. TrackedEntityId: (?<id>\d+)", Opts);
    private static readonly Regex Shard = new(@"shard\[(?<s>[^\]]+)\]", Opts);
    private static readonly Regex FileVersion = new(@"^(?:File|Product)Version:\s*(?<v>[\d.]+)", Opts);
    private static readonly Regex Channel = new(@"[\\/](?<c>LIVE|PTU|EPTU|TECH-PREVIEW|HOTFIX)[\\/]Bin64", Opts | RegexOptions.IgnoreCase);
    private static readonly Regex LocationInventory = new(@"requested inventory for Location\[(?<l>[^\]]+)\]", Opts);
    private static readonly Regex QtSelected = new(@"selected point (?<d>\S+) as their destination", Opts);
    private static readonly Regex QtFuel = new(@"requested fuel calculation to destination (?<d>\S+)", Opts);
    private static readonly Regex QtShip = new(@"\| (?:NOT )?AUTH \| (?<s>[A-Za-z][A-Za-z0-9_]+?)_\d{6,}\[", Opts);
    private static readonly Regex ControlToken = new(@"(?<verb>releasing|granting|taking|acquiring)? ?control token for '(?<s>[A-Za-z][A-Za-z0-9_]+?)_\d{6,}'", Opts);
    private static readonly Regex EndMissionId = new(@"MissionId\[(?<id>[0-9a-fA-F-]{36})\]", Opts);
    private static readonly Regex EndMissionType = new(@"CompletionType\[(?<t>[^\]]+)\]", Opts);
    private static readonly Regex ShopBuy = new(@"shopName\[(?<shop>[^\]]+)\].*?client_price\[(?<price>[\d.]+)\].*?itemName\[(?<item>[^\]]+)\] quantity\[(?<qty>\d+)\]", Opts);
    private static readonly Regex ShopResp = new(@"shopName\[(?<shop>[^\]]+)\].*?result\[(?<r>\w+)\] type\[(?<t>\w+)\]", Opts);
    private static readonly Regex CommodityTrade = new(@"shopName\[(?<shop>[^\]]+)\].*? (?:price|amount)\[(?<total>[\d.]+)\]", Opts);
    private static readonly Regex CommodityId = new(@"resourceGUID\[(?<id>[^\]]+)\]", Opts);
    // A purchase counts in hundredths ("quantity[2800.000000 cSCU]"), a sale in whole SCU ("quantity[28]").
    private static readonly Regex CommodityQuantity = new(@"quantity\[(?<n>[\d.]+)(?<centi> cSCU)?\]", Opts);
    private static readonly Regex CommodityBox = new(@"boxSize\[(?<size>[\d.]+)\] \| unitAmount\[(?<n>\d+)\]", Opts);
    private static readonly Regex Dead = new(@"Actor '(?<a>[^']+)'(?:.*?to zone '(?<z>[^']+)')?", Opts);
    private static readonly Regex DeadVehicle = new(@"ejected from zone '[^']*' \[(?<id>\d+)\]", Opts);
    private static readonly Regex Destroyed = new(@"^Vehicle '[^']*' \[(?<id>\d+)\](?:.*?\(owner player \[(?<owner>\d+)\])?.*? reason \[(?<r>\w+)\].*? killer '(?<k>[^']*)' \[(?<kid>\d+)\]", Opts);
    private static readonly Regex MedBedVehicle = new(@"vehicle name: (?<v>[^,]+)", Opts);
    private static readonly Regex Disconnect = new(@"cause=(?<c>\d+) reason=""(?<r>[^""]*)"".*?isRemote=(?<remote>\d)", Opts);
    private static readonly Regex Quit = new(@"CSystem::Quit invoked with - cause=\d+, reason=(?<r>[^,]+)", Opts);
    private static readonly Regex TelemetryService = new(@"^\[sc\.game\.telemetry\.v1\.GameTelemetryService\]:\s*(?<addr>[\w.:\[\]-]+)", Opts);

    // Notification text recognisers (text already has markup stripped and the trailing ": " removed).
    private static readonly Regex Jurisdiction = new(@"^Entered (?<j>.+?) Jurisdiction$", Opts);
    private static readonly Regex Contract = new(@"^Contract (?<k>Offered|Shared|Accepted|Complete|Completed|Failed|Abandoned|Withdrawn): (?<t>.+)$", Opts);
    private static readonly Regex Objective = new(@"^(?<k>New Objective|Objective Complete): (?<t>.+)$", Opts);
    private static readonly Regex Crime = new(@"^Crime Committed: (?<c>.+)$", Opts);
    // The next line ("Press 'Decline' to forgive...") is the HUD's prompt and is dropped.
    private static readonly Regex CrimeAgainst = new(@"^(?<who>.+?) committed (?<c>.+?) against you\s*(?:\n|$)", Opts);
    private static readonly Regex CrimeStat = new(@"^CrimeStat Rating (?<d>Increased|Decreased|Cleared)", Opts);
    private static readonly Regex Injury = new(@"^(?<sev>Minor|Moderate|Severe|Major) Injury Detected - (?<part>[^-]+?)(?: - Tier (?<tier>\d) Treatment Required)?\s*$", Opts);
    private static readonly Regex Blueprint = new(@"^Received Blueprint: (?<b>.+)$", Opts);
    private static readonly Regex Funds = new(@"^(?<from>.+?) has sent you:\s*(?<amt>[\d,]+) aUEC", Opts | RegexOptions.Singleline);
    // "has joined the channel '<ship> : <owner>'" is the voice channel of a ship, not the party.
    private static readonly Regex PartyMember = new(@"^(?:New Member Joined|Member Left)\s+(?<who>\S+) has (?<s>joined|left) the party\.$", Opts);
    private static readonly Regex PartyOwn = new(@"^You have (?<s>created|joined)\s+party$", Opts);
    private static readonly Regex PartyInvite = new(@"^(?<who>\S+)\s+Party Invite Received\b", Opts);
    // From public parsers; not seen in the 5.0 logs checked.
    private static readonly Regex Party = new(@"^Party\s+(?<who>\S+) (?<s>connected|disconnected)\.$", Opts | RegexOptions.Singleline);

    private const int MaxContinuationLines = 8;
    private const int MaxDestroyedVehicles = 64;
    /// <summary>The last destroyed vehicles, oldest first, and who did it: the player's death line, which follows, does not say.</summary>
    private readonly List<(string VehicleId, string Name, string Id, string Reason)> _destroyed = [];
    private StringBuilder? _pending;
    private DateTimeOffset _pendingTs;
    private int _pendingLines;
    private DateTimeOffset _lastTs = DateTimeOffset.MinValue;
    private GameLogEvent? _lastEmitted;
    private string? _lastHandle, _lastVersion, _ownId;
    private (string Cause, string Reason, DateTimeOffset At)? _lastDisconnect;

    /// <summary>Feeds one physical line; returns the events it completes (usually zero or one).</summary>
    public IReadOnlyList<GameLogEvent> Feed(string rawLine)
    {
        var events = new List<GameLogEvent>(1);
        try
        {
            FeedCore(GameLogLine.Parse(rawLine), events);
            Deduplicate(events);
        }
        catch (Exception ex) when (events.Count == 0)
        {
            // Defensive: a recogniser must never take the reader down. Drop the line.
            LibraryFaults.Report("Game.log: parse", ex);
            _pending = null;
        }
        return events;
    }

    /// <summary>Emits whatever is still buffered (a notification cut off at end of file). Call at end of a replay.</summary>
    public IReadOnlyList<GameLogEvent> Flush()
    {
        var events = new List<GameLogEvent>(1);
        if (_pending is not null) EmitNotification(_pending.ToString(), _pendingTs, events);
        _pending = null;
        return events;
    }

    /// <summary>Forgets any partial notification (the file was truncated or replaced).</summary>
    public void Reset() { _pending = null; _lastTs = DateTimeOffset.MinValue; _lastEmitted = null; _lastHandle = null; _lastVersion = null; _lastDisconnect = null; _ownId = null; _destroyed.Clear(); }

    /// <summary>
    /// The live log repeats some facts many times (the handle on every login/connection line, the
    /// version in two header lines, a disconnect logged by several subsystems). Keep a handle or version
    /// only when it changes, and drop an event identical to the one just emitted (same time included).
    /// </summary>
    private void Deduplicate(List<GameLogEvent> events)
    {
        for (var i = 0; i < events.Count; i++)
        {
            var e = events[i];
            var drop = e switch
            {
                PlayerLoggedIn l when l.Handle == _lastHandle => true,
                GameVersionDetected v when v.Version == _lastVersion => true,
                _ => Equals(e, _lastEmitted),
            };
            if (drop) { events.RemoveAt(i--); continue; }
            if (e is PlayerLoggedIn pl) _lastHandle = pl.Handle;
            if (e is GameVersionDetected gv) _lastVersion = gv.Version;
            if (e is LogStarted) { _lastHandle = null; _lastVersion = null; _lastDisconnect = null; }
            _lastEmitted = e;
        }
    }

    private static CommodityTradeRequested CommodityTradeOf(DateTimeOffset ts, string shop, bool selling, decimal total, string body)
    {
        decimal? scu = CommodityQuantity.Match(body) is { Success: true } q && Number(q.Groups["n"]) is { } n
            ? q.Groups["centi"].Success ? n / 100 : n
            : null;
        var boxes = CommodityBox.Matches(body);
        return new CommodityTradeRequested(ts, shop, selling, total)
        {
            ResourceGuid = CommodityId.Match(body) is { Success: true } r && Guid.TryParse(r.Groups["id"].Value, out var id) ? id : null,
            Scu = scu,
            ScuMatchesBoxes = scu is not null && boxes.Count == 1
                && Number(boxes[0].Groups["size"]) * Number(boxes[0].Groups["n"]) == scu,
        };

        static decimal? Number(Group g)
            => decimal.TryParse(g.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;
    }

    private void FeedCore(GameLogLine line, List<GameLogEvent> events)
    {
        var ts = line.Timestamp ?? _lastTs;
        if (line.Timestamp is { } t) _lastTs = t;

        if (_pending is not null)
        {
            if (line.Level is null && !IsEcho(line))
            {
                _pending.Append('\n').Append(line.Text);
                _pendingLines++;
                var joined = _pending.ToString();
                if (NotifFull.IsMatch(joined))
                {
                    _pending = null;
                    EmitNotification(joined, _pendingTs, events);
                }
                else if (_pendingLines >= MaxContinuationLines)
                {
                    _pending = null; // runaway: give up on this one
                }
                return;
            }
            // A new tagged line arrived before the notification closed: drop the fragment.
            _pending = null;
        }

        if (line.Level is null)
        {
            HandleUntagged(line, ts, events);
            return;
        }

        var tag = line.Tag ?? "";
        var body = line.Body;
        switch (tag)
        {
            case "SHUDEvent_OnNotification":
                if (body.Contains("Added notification \"", StringComparison.Ordinal))
                {
                    if (NotifFull.IsMatch(body)) EmitNotification(body, ts, events);
                    else { _pending = new StringBuilder(body); _pendingTs = ts; _pendingLines = 0; }
                }
                return;
            case "Legacy login response":
                if (Handle.Match(body) is { Success: true } h) events.Add(new PlayerLoggedIn(ts, h.Groups["h"].Value));
                return;
            case "Join PU":
                if (Shard.Match(body) is { Success: true } s) events.Add(new JoinedShard(ts, s.Groups["s"].Value));
                return;
            case "Context Establisher Done":
                if (body.Contains("establisher=\"Network\"", StringComparison.Ordinal) && body.Contains("gamerules=\"SC_Default\"", StringComparison.Ordinal))
                    events.Add(new EnteredUniverse(ts));
                return;
            case "RequestLocationInventory":
                if (LocationInventory.Match(body) is { Success: true } l) events.Add(new LocationChanged(ts, l.Groups["l"].Value));
                return;
            case "Player Selected Quantum Target - Local":
            case "Player Selected Quantum Target - Server Routing":
                if (QtSelected.Match(body) is { Success: true } q) events.Add(new QuantumTargetSelected(ts, q.Groups["d"].Value, ShipOf(body)));
                return;
            case "Player Requested Fuel to Quantum Target - Server Routing":
            case "Player Requested Fuel to Quantum Target - Local":
                if (QtFuel.Match(body) is { Success: true } f) events.Add(new QuantumTargetSelected(ts, f.Groups["d"].Value, ShipOf(body)));
                return;
            case "Quantum Drive Arrived - Arrived at Final Destination":
                events.Add(new QuantumArrived(ts, ShipOf(body)));
                return;
            case "Vehicle Control Flow":
                if (ControlToken.Match(body) is { Success: true } c && !IsJunkVehicle(c.Groups["s"].Value))
                    events.Add(new ShipControlChanged(ts, c.Groups["s"].Value, c.Groups["verb"].Value != "releasing"));
                return;
            case "EndMission":
                if (EndMissionId.Match(body) is { Success: true } id)
                    events.Add(new MissionEnded(ts, id.Groups["id"].Value,
                        EndMissionType.Match(body) is { Success: true } et ? et.Groups["t"].Value : "Unknown"));
                return;
            case "CEntityComponentShopUIProvider::SendShopBuyRequest":
                if (ShopBuy.Match(body) is { Success: true } b
                    && decimal.TryParse(b.Groups["price"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var price)
                    && int.TryParse(b.Groups["qty"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var qty))
                    events.Add(new ShopPurchaseRequested(ts, b.Groups["shop"].Value, b.Groups["item"].Value, qty, price));
                return;
            case "CEntityComponentShopUIProvider::RmShopFlowResponse":
                if (ShopResp.Match(body) is { Success: true } r)
                    events.Add(new ShopResult(ts, r.Groups["shop"].Value,
                        string.Equals(r.Groups["r"].Value, "Success", StringComparison.OrdinalIgnoreCase), r.Groups["t"].Value));
                return;
            case "Vehicle Destroyed":
                if (Destroyed.Match(body) is { Success: true } vd)
                {
                    if (_destroyed.Count >= MaxDestroyedVehicles) _destroyed.RemoveAt(0);
                    _destroyed.Add((vd.Groups["id"].Value, vd.Groups["k"].Value, vd.Groups["kid"].Value, vd.Groups["r"].Value));
                    var killerId = IdOrNull(vd.Groups["kid"].Value);
                    events.Add(new VehicleDestroyed(ts, vd.Groups["id"].Value, IdOrNull(vd.Groups["owner"].Value),
                        killerId is null ? null : vd.Groups["k"].Value, killerId));
                }
                return;
            case "CEntityComponentCommodityUIProvider::SendCommodityBuyRequest":
            case "CEntityComponentCommodityUIProvider::SendCommoditySellRequest":
                if (CommodityTrade.Match(body) is { Success: true } ct
                    && decimal.TryParse(ct.Groups["total"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var total))
                    events.Add(CommodityTradeOf(ts, ct.Groups["shop"].Value, tag.EndsWith("SellRequest", StringComparison.Ordinal), total, body));
                return;
            case "[ActorState] Dead":
                if (Dead.Match(body) is { Success: true } d)
                    events.Add(WithKiller(new PlayerDied(ts, d.Groups["a"].Value, d.Groups["z"].Success ? d.Groups["z"].Value : null), body));
                return;
            case "MED BED HEAL":
                if (body.Contains("Success", StringComparison.Ordinal))
                    events.Add(new MedBedHealed(ts, MedBedVehicle.Match(body) is { Success: true } v ? v.Groups["v"].Value.Trim() : null));
                return;
            case "Channel Disconnected":
                // Each disconnect is logged once per channel (and again as a remote echo), a millisecond apart. Channels
                // to <local> are the front end's loopback, torn down when the client moves from the menu into the
                // universe: not a disconnect.
                if (Disconnect.Match(body) is { Success: true } dc && dc.Groups["remote"].Value == "0"
                    && !body.Contains("remoteAddr=<local>", StringComparison.Ordinal))
                {
                    var (cause, reason) = (dc.Groups["c"].Value, dc.Groups["r"].Value);
                    if (_lastDisconnect is { } last && last.Cause == cause && last.Reason == reason && (ts - last.At).Duration() < TimeSpan.FromSeconds(5))
                        return;
                    _lastDisconnect = (cause, reason, ts);
                    events.Add(new Disconnected(ts, cause, reason));
                }
                return;
            case "CPartyMarkerComponent RWES":
                if (PartyMarker.Match(body) is { Success: true } pm)
                {
                    var markedId = pm.Groups["id"].Value;
                    events.Add(new PartyMarkerSeen(ts, markedId, _ownId is null ? null : markedId == _ownId));
                }
                return;
            case "SystemQuit":
                if (Quit.Match(body) is { Success: true } qu) events.Add(new GameQuit(ts, qu.Groups["r"].Value.Trim()));
                return;
        }

        if (tag.Length > 0 && body.Contains("nickname=\"", StringComparison.Ordinal) && Nickname.Match(body) is { Success: true } n)
        {
            if (OwnId.Match(body) is { Success: true } own) _ownId = own.Groups["id"].Value;
            events.Add(new PlayerLoggedIn(ts, n.Groups["h"].Value));
        }
    }

    /// <summary>The log writes 0 for "nobody"; an id the line leaves out is empty.</summary>
    private static string? IdOrNull(string id) => id is "0" or "" ? null : id;

    /// <summary>Adds who destroyed the vehicle the player died in, unless it was nobody, the player or the vehicle itself.</summary>
    private PlayerDied WithKiller(PlayerDied death, string body)
    {
        if (DeadVehicle.Match(body) is not { Success: true } m) return death;
        var vehicleId = m.Groups["id"].Value;
        var killer = _destroyed.FindLast(x => x.VehicleId == vehicleId);
        if (string.IsNullOrWhiteSpace(killer.Name) // no such vehicle, or no name
            || killer.Id == "0" || killer.Id == vehicleId
            || string.Equals(killer.Name, death.Actor, StringComparison.OrdinalIgnoreCase))
            return death;
        // An entity's name ends in its own id; a player's handle does not.
        var byPlayer = !killer.Name.EndsWith("_" + killer.Id, StringComparison.Ordinal);
        // In a collision the "killer" can be whatever the ship hit, such as a gun off a wreck.
        if (!byPlayer && killer.Reason == "Collision") return death;
        return death with { Killer = killer.Name, KilledByPlayer = byPlayer };
    }

    private static void HandleUntagged(GameLogLine line, DateTimeOffset ts, List<GameLogEvent> events)
    {
        var body = line.Body;
        if (body.StartsWith("Log started on", StringComparison.Ordinal)) { events.Add(new LogStarted(ts)); return; }
        if (FileVersion.Match(body) is { Success: true } v) { events.Add(new GameVersionDetected(ts, v.Groups["v"].Value)); return; }
        if (body.StartsWith("Executable:", StringComparison.Ordinal) && Channel.Match(body) is { Success: true } c)
        {
            events.Add(new ChannelDetected(ts, c.Groups["c"].Value.ToUpperInvariant()));
            return;
        }
        if (body.StartsWith("[CSessionManager::OnClientSpawned] Spawned!", StringComparison.Ordinal)) { events.Add(new PlayerSpawned(ts)); return; }
        if (TelemetryService.Match(body) is { Success: true } t) events.Add(new TelemetryServiceListening(ts, t.Groups["addr"].Value));
    }

    /// <summary>The HUD echoes every notification on an indented line starting with a quote; those carry nothing new.</summary>
    private static bool IsEcho(GameLogLine line) => line.Text.Length > 0 && char.IsWhiteSpace(line.Text[0]) && line.Body.StartsWith('"');

    private static string? ShipOf(string body) => QtShip.Match(body) is { Success: true } m ? m.Groups["s"].Value : null;

    private static bool IsJunkVehicle(string cls)
    {
        var lower = cls.ToLowerInvariant();
        return lower.Contains("elevator") || lower.Contains("turret") || lower.Contains("tractor") || lower.Contains("chair") || lower.Contains("seat");
    }

    private void EmitNotification(string body, DateTimeOffset ts, List<GameLogEvent> events)
    {
        var m = NotifFull.Match(body);
        var text = m.Success ? m.Groups["text"].Value : body;
        text = Markup.Replace(text, "");
        text = text.Replace("\r", "").Trim();
        if (text.EndsWith(':')) text = text[..^1].TrimEnd();
        text = Regex.Replace(text, @"[ \t]+", " ").Trim();

        var missionId = NotifMission.Match(body) is { Success: true } mid && mid.Groups["id"].Value != "00000000-0000-0000-0000-000000000000"
            ? mid.Groups["id"].Value : null;

        events.Add(Classify(text, ts, missionId));
    }

    internal static GameLogEvent Classify(string text, DateTimeOffset ts, string? missionId)
    {
        if (text.StartsWith("Entering Armistice Zone", StringComparison.Ordinal)) return new ArmisticeChanged(ts, true);
        if (text.StartsWith("Leaving Armistice Zone", StringComparison.Ordinal)) return new ArmisticeChanged(ts, false);
        if (text.StartsWith("Entered Monitored Space", StringComparison.Ordinal)) return new MonitoredSpaceChanged(ts, true);
        if (text.StartsWith("Exited Monitored Space", StringComparison.Ordinal)) return new MonitoredSpaceChanged(ts, false);
        if (text.StartsWith("Entering Private Property", StringComparison.Ordinal)) return new PrivatePropertyChanged(ts, true);
        if (text.StartsWith("Leaving Private Property", StringComparison.Ordinal)) return new PrivatePropertyChanged(ts, false);
        if (Jurisdiction.Match(text) is { Success: true } j) return new JurisdictionEntered(ts, j.Groups["j"].Value.Trim());
        if (Contract.Match(text) is { Success: true } c)
        {
            var change = c.Groups["k"].Value switch
            {
                "Offered" => ContractChange.Offered,
                "Shared" => ContractChange.Shared,
                "Accepted" => ContractChange.Accepted,
                "Complete" or "Completed" => ContractChange.Completed,
                "Failed" => ContractChange.Failed,
                "Abandoned" => ContractChange.Abandoned,
                _ => ContractChange.Withdrawn,
            };
            return new ContractUpdated(ts, change, CleanTitle(c.Groups["t"].Value), missionId);
        }
        if (Objective.Match(text) is { Success: true } o) return new ObjectiveUpdated(ts, o.Groups["t"].Value.Trim(), o.Groups["k"].Value == "Objective Complete");
        if (Crime.Match(text) is { Success: true } cr) return new CrimeCommitted(ts, cr.Groups["c"].Value.Trim());
        if (CrimeAgainst.Match(text) is { Success: true } ca) return new CrimeAgainstPlayer(ts, ca.Groups["who"].Value.Trim(), ca.Groups["c"].Value.Trim());
        if (CrimeStat.Match(text) is { Success: true } cs)
            return new CrimeStatChanged(ts, cs.Groups["d"].Value switch { "Increased" => 1, "Decreased" => -1, _ => 0 });
        if (Injury.Match(text) is { Success: true } inj)
            return new InjuryDetected(ts, inj.Groups["sev"].Value, inj.Groups["part"].Value.Trim(),
                inj.Groups["tier"].Success ? int.Parse(inj.Groups["tier"].Value, CultureInfo.InvariantCulture) : null);
        if (Blueprint.Match(text) is { Success: true } bp) return new BlueprintReceived(ts, CleanTitle(bp.Groups["b"].Value));
        if (Funds.Match(text) is { Success: true } f
            && long.TryParse(f.Groups["amt"].Value.Replace(",", ""), NumberStyles.Integer, CultureInfo.InvariantCulture, out var amt))
            return new FundsReceived(ts, f.Groups["from"].Value.Trim(), amt);
        if (PartyMember.Match(text) is { Success: true } pm) return new PartyMemberChanged(ts, pm.Groups["who"].Value, pm.Groups["s"].Value == "joined");
        if (PartyOwn.Match(text) is { Success: true } po) return new PartyChanged(ts, po.Groups["s"].Value == "created" ? PartyChange.Created : PartyChange.Joined);
        if (text == "You have left the party.") return new PartyChanged(ts, PartyChange.Left);
        if (text.StartsWith("Party Disbanded", StringComparison.Ordinal)) return new PartyChanged(ts, PartyChange.Disbanded);
        if (PartyInvite.Match(text) is { Success: true } pi) return new PartyInviteReceived(ts, pi.Groups["who"].Value);
        if (Party.Match(text) is { Success: true } p) return new PartyMemberChanged(ts, p.Groups["who"].Value, p.Groups["s"].Value == "connected");
        return new HudNotification(ts, text, missionId);
    }

    /// <summary>Drops trailing reward tags like <c>[250 Rep] [BP]</c> from a contract or blueprint title.</summary>
    private static string CleanTitle(string t) => Regex.Replace(t, @"(\s*\[[^\]]*\])+\s*$", "").Trim();
}
