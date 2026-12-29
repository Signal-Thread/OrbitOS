using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexus.Core.Telemetry;
using OrbitOS.App.Services;
using OrbitOS.App.Settings;
using SignalThread.Orbit.GameLog;
using StarCitizen.Community.Uex;
using StarCitizen.Community.Wiki;

namespace OrbitOS.App.ViewModels;

/// <summary>
/// The Trade log card: sends the player's commodity trades to their own UEX trade log. Game.log says how much was
/// traded and for what total, but names neither the commodity nor the place and never says whether the trade went
/// through. So a trade is sent by itself only when nothing about it is a guess: the balance changed by its total, live
/// telemetry says where the player is and exactly one UEX terminal fits, the commodity is known, and the amount is
/// whole SCU in one size of box. Any other trade waits on the card for the player to check, send or drop.
/// UI thread only. Trades waiting on the card are not kept when OrbitOS closes.
/// </summary>
public sealed partial class ScTradeLogViewModel : ObservableObject
{
    /// <summary>How long a trade's money may take to arrive before the player is asked about it.</summary>
    internal static readonly TimeSpan ConfirmWindow = ScEarningsTracker.TradeWindow + TimeSpan.FromSeconds(5);
    private const int MaxFinished = 10;
    private const string Area = "UEX trade log: send";
    private const string Off = "The trade log is off in Settings.";

    private readonly Func<UexTradeLogSettings> _settings;
    private readonly Func<UexClient> _uex;
    private readonly Func<ScWikiClient> _wiki;
    private readonly Func<DateTimeOffset> _clock;
    private readonly OnlineLookups _lookups;

    /// <summary>Creates the card's state; nothing is sent or looked up until a trade is added.</summary>
    public ScTradeLogViewModel(Func<UexTradeLogSettings> settings, Func<UexClient> uex, Func<ScWikiClient> wiki, Func<DateTimeOffset> clock)
    {
        (_settings, _uex, _wiki, _clock) = (settings, uex, wiki, clock);
        _lookups = new OnlineLookups(() => settings().Enabled ? null : Off);
        Refresh();
    }

    /// <summary>The trades of this session, newest first.</summary>
    public ObservableCollection<ScTradeLogEntry> Entries { get; } = new();

    /// <summary>The line at the top of the card.</summary>
    [ObservableProperty] private string _status = "";

    /// <summary>Notes a trade the player just requested at a terminal, unless the trade log is off.</summary>
    /// <param name="trade">The trade from Game.log.</param>
    /// <param name="place">Where the player is, outermost first.</param>
    /// <param name="placeIsLive">True when <paramref name="place"/> is from live telemetry, not from an older log line.</param>
    public void Add(CommodityTradeRequested trade, IReadOnlyList<string> place, bool placeIsLive)
    {
        if (!_settings().Enabled) return;
        var entry = new ScTradeLogEntry(this, trade, place, placeIsLive, _lookups.Scope());
        Entries.Insert(0, entry);
        foreach (var old in Entries.Where(e => e.IsFinished).Skip(MaxFinished).ToList()) Entries.Remove(old);
        LookUpAsync(entry).Forget("UEX trade log: look up");
    }

    /// <summary>The balance changed by the trade's total, so it went through.</summary>
    public void Confirm(CommodityTradeRequested trade)
    {
        if (Entries.FirstOrDefault(e => ReferenceEquals(e.Trade, trade)) is not { } entry) return;
        entry.Confirmed = true;
        Decide(entry);
    }

    /// <summary>Every dashboard tick: asks about trades whose money never came, and shows whether sending is on.</summary>
    public void Refresh()
    {
        foreach (var e in Entries.ToList()) Decide(e);
        var s = _settings();
        var waiting = Entries.Count(e => e.NeedsPlayer);
        Status = !s.HasKeys && s.KeysUnreadable ? "Your UEX keys can't be read: open Settings to unlock your keyring."
            : !s.HasKeys ? "Add your UEX app token and secret key in Settings."
            : waiting > 0 ? $"{waiting.ToString(CultureInfo.InvariantCulture)} to check"
            : s.TestMode ? "Test mode: trades go to UEX marked as tests." : "Trades are added to your UEX trade log.";
    }

    /// <summary>Drops every trade (developer mode was switched).</summary>
    internal void Clear()
    {
        foreach (var e in Entries) e.Lookup.Cancel();
        Entries.Clear();
    }

    /// <summary>
    /// The session ended, so nothing will confirm the trades still in progress: the player decides about those. One
    /// that is already on its way to UEX is left alone, since UEX may have saved it.
    /// </summary>
    internal void Stop()
    {
        _lookups.CancelAll();
        foreach (var e in Entries.Where(e => !e.IsAsked && !e.IsSending && !e.IsFinished))
            e.Ask("OrbitOS stopped following the game before this trade was done. Check it before you send it.");
    }

    /// <summary>The player may just have turned the trade log off: end its lookups now.</summary>
    internal void FollowConsent()
    {
        if (_lookups.Blocked is not null) _lookups.CancelAll();
    }

    /// <summary>Developer mode: made-up trades that are never sent.</summary>
    internal void ShowSample(IReadOnlyList<UexTerminal> terminals, DateTimeOffset now)
    {
        Clear();
        Entries.Add(Sample(new CommodityTradeRequested(now, "SCShop_Admin", true, 121_500) { Scu = 40, ScuMatchesBoxes = true }, 2, "Agricium",
            "Check this trade: more than one terminal fits."));
        var sent = Sample(new CommodityTradeRequested(now.AddMinutes(-20), "SCShop_Admin", false, 96_000) { Scu = 40, ScuMatchesBoxes = true }, 1, "Laranite", "");
        sent.Terminal = terminals[0];
        sent.Finish("Added to your UEX trade log.");
        Entries.Add(sent);

        ScTradeLogEntry Sample(CommodityTradeRequested trade, int id, string name, string ask)
        {
            var e = new ScTradeLogEntry(this, trade, [], true, _lookups.Scope()) { IsSample = true, IsLookingUp = false, Confirmed = true };
            e.Commodities = [new UexCommodity(id, name, null, null, false, true, true, false, true, true)];
            e.Commodity = e.Commodities[0];
            e.Terminals = terminals;
            e.Ask(ask);
            return e;
        }
    }

    internal void Drop(ScTradeLogEntry entry)
    {
        entry.Lookup.Cancel();
        Entries.Remove(entry);
    }

    /// <summary>The player pressed Send. A trade still missing its commodity or terminal is looked up again instead.</summary>
    internal async Task SendByHandAsync(ScTradeLogEntry entry)
    {
        if (entry.IsSample) { entry.Finish("Sample trade: nothing was sent."); return; }
        if (_lookups.Blocked is { } off) { entry.Ask(off); return; }
        if (entry.Commodities.Count == 0 || entry.Terminals.Count == 0)
        {
            entry.IsAsked = false;
            await LookUpAsync(entry).ConfigureAwait(true);
            return;
        }
        await SendAsync(entry).ConfigureAwait(true);
    }

    private async Task LookUpAsync(ScTradeLogEntry e)
    {
        using var run = e.Lookup.Begin();
        e.IsLookingUp = true;
        try
        {
            var uex = _uex();
            var commodities = await run.AskAsync(uex.GetCommoditiesAsync).ConfigureAwait(true);
            var known = commodities.FirstOrDefault(c => c.GameId is not null && c.GameId == e.Trade.ResourceGuid);
            if (known is null && commodities.Count > 0 && e.Trade.ResourceGuid is { } id
                && await run.AskAsync(ct => _wiki().GetCommodityNameAsync(id, ct)).ConfigureAwait(true) is { } name)
            {
                var same = commodities.Where(c => SameCommodity(c.Name, name)).ToList();
                if (same.Count == 1) known = same[0];
            }
            e.Commodities = commodities.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToList();
            e.Commodity = known;
            e.CommodityIsKnown = known is not null;

            var terminals = (await run.AskAsync(ct => uex.GetTerminalsAsync(ct: ct)).ConfigureAwait(true)).Where(t => t.IsAvailable).ToList();
            var here = TerminalsFor(terminals, e.Place, e.Trade.Shop);
            e.Terminals = here.Count > 0 ? here : terminals.OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase).ToList();
            e.Terminal = here.Count == 1 ? here[0] : null;
            e.TerminalIsKnown = here.Count == 1 && e.PlaceIsLive;
        }
        catch (OperationCanceledException) when (run.Token.IsCancellationRequested)
        {
            // Dropped or replaced: this trade is not ours to touch any more. Otherwise the trade log was turned off or
            // the session ended, which Decide asks the player about.
        }
        finally { if (run.IsLatest) e.IsLookingUp = false; }
        if (run.IsLatest) Decide(e);
    }

    /// <summary>The terminals the trade can have been made at. A station's Admin office and its shop are separate terminals on UEX.</summary>
    internal static IReadOnlyList<UexTerminal> TerminalsFor(IEnumerable<UexTerminal> terminals, IReadOnlyList<string> place, string shop)
    {
        var here = UexRoutePlanner.FindTerminals(terminals, place);
        if (here.Count < 2 || !shop.Contains("Admin", StringComparison.OrdinalIgnoreCase)) return here;
        var admin = here.Where(t => t.Name.StartsWith("Admin", StringComparison.OrdinalIgnoreCase)).ToList();
        return admin.Count == 1 ? admin : here;
    }

    /// <summary>The Wiki and UEX agree on names except for unrefined goods, "(Ore)" on one and sometimes "(Raw)" on the other.</summary>
    internal static bool SameCommodity(string a, string b) => Key(a) == Key(b);

    private static string Key(string name)
    {
        var text = name.ToLowerInvariant().Replace("(ore)", "(raw)", StringComparison.Ordinal);
        return new string(text.Where(char.IsLetterOrDigit).ToArray());
    }

    /// <summary>Sends a trade that is certain, asks about one that isn't, and leaves one still in progress alone.</summary>
    private void Decide(ScTradeLogEntry e)
    {
        if (e.IsLookingUp || e.IsSending || e.IsAsked || e.IsFinished) return;
        if (!e.Confirmed && _clock() - e.Trade.Timestamp < ConfirmWindow) return;

        // Switched off while the trade was in progress: that takes back the permission to send by itself.
        var s = _settings();
        var doubts = new List<string>();
        if (!e.Confirmed) doubts.Add("your balance didn't change by this amount, so it may not have gone through");
        if (e.Commodities.Count == 0 || e.Terminals.Count == 0) doubts.Add("UEX's lists could not be loaded (press Send to try again)");
        else
        {
            if (!e.CommodityIsKnown) doubts.Add("the commodity isn't known");
            if (!e.TerminalIsKnown) doubts.Add(e.Terminal is not null ? "the terminal is from your last known location" : "pick the terminal");
        }
        if (e.Trade.Scu is null) doubts.Add("the log gave no amount");
        else if (!e.Trade.ScuMatchesBoxes || e.Trade.Scu != e.Scu) doubts.Add("the amount in SCU may be off");
        if (!s.Enabled) doubts.Add("the trade log is off");
        else if (!s.HasKeys) doubts.Add(s.KeysUnreadable ? "your UEX keys can't be read" : "your UEX keys are missing in Settings");

        if (doubts.Count > 0) e.Ask("Check this trade: " + string.Join("; ", doubts) + ".");
        else SendAsync(e).Forget("UEX trade log: send by itself");
    }

    private async Task SendAsync(ScTradeLogEntry e)
    {
        var s = _settings();
        if (e.IsSending || e.IsFinished || !Entries.Contains(e)) return;
        if (!s.Enabled) { e.Ask(Off); return; }
        if (!s.HasKeys)
        {
            e.Ask(s.KeysUnreadable ? "Your UEX keys can't be read. Open Settings to unlock your keyring, then press Send."
                : "Add your UEX app token and secret key in Settings, then press Send.");
            return;
        }
        if (e.Commodity is not { } commodity || e.Terminal is not { } terminal) { e.Ask("Pick the commodity and the terminal, then press Send."); return; }
        if (e.Scu is not { } scu || e.PricePerScu is not { } price) { e.Ask("The log gave no amount, so this trade can't be sent."); return; }

        e.IsSending = true;
        try
        {
            // Nothing cancels this: UEX may have saved the trade already, and then only its answer says so.
            var test = s.TestMode;
            var r = await _uex().AddUserTradeAsync(new UexUserTrade(terminal.Id, commodity.Id, e.Trade.Selling, scu, price),
                s.AppToken!, s.SecretKey!, production: !test).ConfigureAwait(true);
            if (r.Ok)
            {
                UserPrompts.Clear(Area);
                e.Finish(test ? "Sent to UEX as a test." : "Added to your UEX trade log.");
            }
            else e.Ask(Explain(r));
        }
        finally { e.IsSending = false; }
    }

    private static string Explain(UexTradeResult r)
    {
        // Sending again could log the trade twice, so that is the player's call.
        if (!r.Answered) return "UEX didn't confirm this trade. It may have been saved: check your trade log on UEX before you send it again.";
        var fix = r.Status switch
        {
            "missing_secret_key" or "invalid_secret_key" or "user_not_found" => "UEX doesn't accept your secret key. Copy it again from your UEX profile into Settings.",
            "user_not_verified" => "UEX needs your RSI account verified before it takes trades. You can do that in your UEX profile.",
            "user_not_allowed" => "UEX says your account can't add trades.",
            _ when r.HttpStatus is 401 or 403 => "UEX doesn't accept your app token. Check it under My Apps on UEX.",
            _ => null,
        };
        if (fix is not null)
        {
            Failures.Prompt(Area, fix);
            return fix;
        }
        return $"UEX refused this trade ({r.Status ?? "HTTP " + r.HttpStatus.ToString(CultureInfo.InvariantCulture)}).";
    }
}

/// <summary>One trade on the Trade log card.</summary>
public sealed partial class ScTradeLogEntry : ObservableObject
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private readonly ScTradeLogViewModel _log;

    internal ScTradeLogEntry(ScTradeLogViewModel log, CommodityTradeRequested trade, IReadOnlyList<string> place, bool placeIsLive, LookupScope lookup)
    {
        (_log, Trade, Place, PlaceIsLive, Lookup) = (log, trade, place, placeIsLive, lookup);
        // UEX takes whole SCU. The price is worked out from the rounded amount, so the total stays what was paid.
        if (trade.Scu is > 0 and <= 1_000_000 and var exact)
        {
            Scu = Math.Max(1, (int)Math.Round(exact, MidpointRounding.AwayFromZero));
            PricePerScu = Math.Round(trade.Total / Scu.Value, 4);
        }
    }

    internal CommodityTradeRequested Trade { get; }
    /// <summary>Looks up the commodity and the terminals; ended when the trade is dropped.</summary>
    internal LookupScope Lookup { get; }
    internal IReadOnlyList<string> Place { get; }
    internal bool PlaceIsLive { get; }
    internal int? Scu { get; }
    internal decimal? PricePerScu { get; }
    internal bool Confirmed { get; set; }
    internal bool CommodityIsKnown { get; set; }
    internal bool TerminalIsKnown { get; set; }
    internal bool IsLookingUp { get; set; } = true;
    internal bool IsSample { get; init; }

    /// <summary>What the player can pick from: every UEX commodity.</summary>
    [ObservableProperty] private IReadOnlyList<UexCommodity> _commodities = [];
    /// <summary>What was traded, once known or picked.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Title))] private UexCommodity? _commodity;
    /// <summary>What the player can pick from: the terminals at their location, or every one when none fits.</summary>
    [ObservableProperty] private IReadOnlyList<UexTerminal> _terminals = [];
    /// <summary>Where it was traded, once known or picked.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Detail))] private UexTerminal? _terminal;
    /// <summary>What happened to the trade, or what the player should check.</summary>
    [ObservableProperty] private string _message = "Waiting for your balance to change…";
    /// <summary>Waiting for the player to send or drop it.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NeedsPlayer))] private bool _isAsked;
    /// <summary>On its way to UEX.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NeedsPlayer))] private bool _isSending;
    /// <summary>Accepted by UEX.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NeedsPlayer))] private bool _isFinished;

    /// <summary>Shows the pickers and buttons.</summary>
    public bool NeedsPlayer => IsAsked && !IsSending && !IsFinished;

    /// <summary>"Sold 28 SCU Recycled Material Composite".</summary>
    public string Title => $"{(Trade.Selling ? "Sold" : "Bought")} {Scu?.ToString("N0", Inv) ?? "?"} SCU {Commodity?.Name ?? "unknown goods"}";

    /// <summary>"7,711 per SCU · 215,908 aUEC · Ashland".</summary>
    public string Detail => string.Join(" · ", new[]
    {
        PricePerScu is { } p ? p.ToString("#,0.##", Inv) + " per SCU" : null,
        Trade.Total.ToString("N0", Inv) + " aUEC",
        Terminal?.Name,
    }.Where(x => x is not null));

    internal void Ask(string message) => (Message, IsAsked) = (message, true);

    internal void Finish(string message) => (Message, IsAsked, IsFinished) = (message, false, true);

    [RelayCommand]
    private Task SendAsync() => _log.SendByHandAsync(this);

    [RelayCommand]
    private void Drop() => _log.Drop(this);
}
