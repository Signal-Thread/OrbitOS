using System.Globalization;
using System.Resources;

namespace OrbitOS.App.Resources;

/// <summary>
/// Typed access to <c>StarCitizenStrings.resx</c>: the EXPERIMENTAL Star Citizen dashboard's card titles and
/// default workspace tab names. Looked up per call against <see cref="CultureInfo.CurrentUICulture"/>.
/// </summary>
public static class StarCitizenStrings
{
    private static readonly ResourceManager Resources =
        new("OrbitOS.App.Resources.StarCitizenStrings", typeof(StarCitizenStrings).Assembly);

    /// <summary>Card title: the RSI handle, aUEC, activity and seat.</summary>
    public static string CardPilot => Get(nameof(CardPilot));
    /// <summary>Card title: the character's vitals.</summary>
    public static string CardVitals => Get(nameof(CardVitals));
    /// <summary>Card title: the vehicle being flown.</summary>
    public static string CardFlight => Get(nameof(CardFlight));
    /// <summary>Card title: weapons, countermeasures and warnings.</summary>
    public static string CardCombat => Get(nameof(CardCombat));
    /// <summary>Card title: shields by face and hull around the ship outline.</summary>
    public static string CardShipStatus => Get(nameof(CardShipStatus));
    /// <summary>Card title: session and performance (shard, ping, server and client FPS).</summary>
    public static string CardPerformance => Get(nameof(CardPerformance));
    /// <summary>Card title: ship specs from the community wiki.</summary>
    public static string CardSpecs => Get(nameof(CardSpecs));
    /// <summary>Card title: trade runs.</summary>
    public static string CardTrade => Get(nameof(CardTrade));
    /// <summary>Card title: commodity trades sent to the player's UEX trade log.</summary>
    public static string CardTradeLog => Get(nameof(CardTradeLog));
    /// <summary>Card title: a ship's cargo grids, filled with boxes.</summary>
    public static string CardCargoGrid => Get(nameof(CardCargoGrid));
    /// <summary>Card title: rock signatures, ore prices and refineries.</summary>
    public static string CardMining => Get(nameof(CardMining));
    /// <summary>Card title: wreck signatures and salvage prices.</summary>
    public static string CardSalvage => Get(nameof(CardSalvage));
    /// <summary>Card title: the player's ranks with each faction.</summary>
    public static string CardReputation => Get(nameof(CardReputation));
    /// <summary>Card title: chosen blueprints and the missions that reward them.</summary>
    public static string CardBlueprints => Get(nameof(CardBlueprints));
    /// <summary>Card title: what a blueprint needs, what that costs and where to mine it.</summary>
    public static string CardCrafting => Get(nameof(CardCrafting));
    /// <summary>Card title: aUEC earned this session.</summary>
    public static string CardEarnings => Get(nameof(CardEarnings));
    /// <summary>Card title: location and jurisdiction.</summary>
    public static string CardLocation => Get(nameof(CardLocation));
    /// <summary>Card title: contracts.</summary>
    public static string CardContracts => Get(nameof(CardContracts));
    /// <summary>Card title: injuries, crime and deaths.</summary>
    public static string CardHealth => Get(nameof(CardHealth));
    /// <summary>Card title: the party.</summary>
    public static string CardParty => Get(nameof(CardParty));
    /// <summary>Card title: the merged event timeline.</summary>
    public static string CardTimeline => Get(nameof(CardTimeline));
    /// <summary>Card title: buttons that press game actions (opt-in).</summary>
    public static string CardActions => Get(nameof(CardActions));
    /// <summary>Alert: the game wants a passphrase and none is known.</summary>
    public static string ProblemNeedsPassphrase => Get(nameof(ProblemNeedsPassphrase));
    /// <summary>Alert: the game refused the passphrase.</summary>
    public static string ProblemPassphraseRefused => Get(nameof(ProblemPassphraseRefused));
    /// <summary>Alert: Game Telemetry was never turned on in the game.</summary>
    public static string ProblemTelemetryOff => Get(nameof(ProblemTelemetryOff));
    /// <summary>Alert: the game is running, but its log was not found.</summary>
    public static string ProblemNoGameLog => Get(nameof(ProblemNoGameLog));
    /// <summary>Alert: reading the log keeps failing.</summary>
    public static string ProblemGameLogUnreadable => Get(nameof(ProblemGameLogUnreadable));

    /// <summary>Default tab holding every card.</summary>
    public static string TabOverview => Get(nameof(TabOverview));
    /// <summary>Default tab for flying and fighting.</summary>
    public static string TabFlight => Get(nameof(TabFlight));
    /// <summary>Default tab for walking around (follows the player off a ship).</summary>
    public static string TabFoot => Get(nameof(TabFoot));
    /// <summary>Default tab for trading.</summary>
    public static string TabTrade => Get(nameof(TabTrade));
    /// <summary>Default tab for the session: earnings, contracts, crime, party, timeline.</summary>
    public static string TabSession => Get(nameof(TabSession));
    /// <summary>Default tab for mining.</summary>
    public static string TabMining => Get(nameof(TabMining));
    /// <summary>Default tab for salvage.</summary>
    public static string TabSalvage => Get(nameof(TabSalvage));
    /// <summary>Default tab for blueprints and crafting.</summary>
    public static string TabCrafting => Get(nameof(TabCrafting));
    /// <summary>Name a commander can give a tab to have combat switch to it.</summary>
    public static string TabCombat => Get(nameof(TabCombat));
    /// <summary>Name a commander can give a tab to have scanning switch to it.</summary>
    public static string TabScan => Get(nameof(TabScan));

    /// <summary>Tooltip on a card's width toggle.</summary>
    public static string WidthTip => Get(nameof(WidthTip));
    /// <summary>Tooltip on a card's collapse toggle.</summary>
    public static string CollapseTip => Get(nameof(CollapseTip));
    /// <summary>Tooltip on a card's move button.</summary>
    public static string MoveTip => Get(nameof(MoveTip));
    /// <summary>Card move menu: one place up its column.</summary>
    public static string MoveUp => Get(nameof(MoveUp));
    /// <summary>Card move menu: one place down its column.</summary>
    public static string MoveDown => Get(nameof(MoveDown));
    /// <summary>Card move menu: to the column on the left.</summary>
    public static string MoveLeft => Get(nameof(MoveLeft));
    /// <summary>Card move menu: to the column on the right.</summary>
    public static string MoveRight => Get(nameof(MoveRight));

    /// <summary>Screen-reader name of a card's move button.</summary>
    public static string MoveName(string title) => ForCard(nameof(MoveNameFormat), title);
    /// <summary>Screen-reader name of the collapse toggle on an open card.</summary>
    public static string CollapseName(string title) => ForCard(nameof(CollapseNameFormat), title);
    /// <summary>Screen-reader name of the collapse toggle on a collapsed card.</summary>
    public static string ExpandName(string title) => ForCard(nameof(ExpandNameFormat), title);
    /// <summary>Screen-reader name of the width toggle on a one-column card.</summary>
    public static string WidenName(string title) => ForCard(nameof(WidenNameFormat), title);
    /// <summary>Screen-reader name of the width toggle on a two-column card.</summary>
    public static string NarrowName(string title) => ForCard(nameof(NarrowNameFormat), title);

    /// <summary>
    /// The independence disclaimer the Star Citizen Developer Terms require on every release. Exact wording:
    /// keep it in step with the README and docs/STAR_CITIZEN.md.
    /// </summary>
    public static string Disclaimer => Get(nameof(Disclaimer));
    /// <summary>Settings: which kills save a replay.</summary>
    public static string ReplayShipKillHint => Get(nameof(ReplayShipKillHint));
    /// <summary>Settings: which crimes save a replay.</summary>
    public static string ReplayCrimeStatHint => Get(nameof(ReplayCrimeStatHint));
    /// <summary>Settings: what saving a replay does and needs.</summary>
    public static string ReplayHint => Get(nameof(ReplayHint));
    /// <summary>Settings: the replay that is on ({0}).</summary>
    public static string ReplayStatusOn => Get(nameof(ReplayStatusOn));
    /// <summary>Settings: none is on.</summary>
    public static string ReplayStatusOff => Get(nameof(ReplayStatusOff));
    /// <summary>Settings: NVIDIA's did not come on after its button.</summary>
    public static string ReplayNvidiaNotTurnedOn => Get(nameof(ReplayNvidiaNotTurnedOn));
    /// <summary>Settings: the Game Bar's setting was changed.</summary>
    public static string ReplayGameBarTurnedOn => Get(nameof(ReplayGameBarTurnedOn));
    /// <summary>Settings: the Game Bar's setting could not be changed.</summary>
    public static string ReplayGameBarNotTurnedOn => Get(nameof(ReplayGameBarNotTurnedOn));
    /// <summary>Settings: not Windows.</summary>
    public static string ReplayStatusUnsupported => Get(nameof(ReplayStatusUnsupported));
    /// <summary>Prompt: no replay was on at a death.</summary>
    public static string ReplayNoneOn => Get(nameof(ReplayNoneOn));
    /// <summary>Prompt: the Xbox Game Bar wrote no clip after a death.</summary>
    public static string ReplayNotSavedXbox => Get(nameof(ReplayNotSavedXbox));
    /// <summary>Prompt: NVIDIA wrote no clip after a death.</summary>
    public static string ReplayNotSavedNvidia => Get(nameof(ReplayNotSavedNvidia));
    /// <summary>
    /// What OrbitOS does with data, shown in the first-run prompt and Settings:
    /// local only, the two opt-ins, and the support/privacy contact.
    /// </summary>
    public static string ModeDisclosure => Get(nameof(ModeDisclosure));
    /// <summary>What the fabricator reader looks at, shown before it is turned on and in Settings.</summary>
    public static string FabricatorReaderExplained => Get(nameof(FabricatorReaderExplained));
    /// <summary>What the reputation reader looks at.</summary>
    public static string ReputationReaderExplained => Get(nameof(ReputationReaderExplained));
    /// <summary>What the signature reader looks at.</summary>
    public static string SignatureReaderExplained => Get(nameof(SignatureReaderExplained));
    /// <summary>What the refinery reader looks at.</summary>
    public static string RefineryReaderExplained => Get(nameof(RefineryReaderExplained));
    /// <summary>What the contract reader looks at.</summary>
    public static string ContractReaderExplained => Get(nameof(ContractReaderExplained));
    /// <summary>What the salvage reader looks at.</summary>
    public static string SalvageReaderExplained => Get(nameof(SalvageReaderExplained));
    /// <summary>The About notice (Settings and the open-source window): compatibility statement plus disclaimer.</summary>
    public static string AboutNotice => Get(nameof(AboutNotice));
    /// <summary>Support and privacy contact address.</summary>
    public const string SupportContact = "support@signal-and-thread.com";

    // Keys used only through ForCard, kept as members so nameof() catches a rename.
    private const string MoveNameFormat = nameof(MoveNameFormat);
    private const string CollapseNameFormat = nameof(CollapseNameFormat);
    private const string ExpandNameFormat = nameof(ExpandNameFormat);
    private const string WidenNameFormat = nameof(WidenNameFormat);
    private const string NarrowNameFormat = nameof(NarrowNameFormat);

    private static string ForCard(string key, string title) => Get(key).Replace("{title}", title, StringComparison.Ordinal);

    private static string Get(string key) => Resources.GetString(key, CultureInfo.CurrentUICulture) ?? key;
}
