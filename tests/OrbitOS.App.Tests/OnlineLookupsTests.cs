using OrbitOS.App.Services;
using OrbitOS.App.ViewModels;
using StarCitizen.Community.Wiki;

namespace OrbitOS.App.Tests;

/// <summary>The consent boundary every lookup goes through, and the Ship specs card on top of it. No network.</summary>
public sealed class OnlineLookupsTests
{
    private string? _blocked;
    private readonly OnlineLookups _lookups;

    public OnlineLookupsTests() => _lookups = new OnlineLookups(() => _blocked);

    [Fact]
    public async Task Nothing_is_asked_while_lookups_are_off()
    {
        _blocked = "Off.";
        using var run = _lookups.Scope().Begin();
        var asked = 0;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run.AskAsync(_ => Task.FromResult(++asked)));
        Assert.Equal(0, asked);
        Assert.True(run.IsLatest);
        Assert.Equal("Off.", _lookups.Stopped);
    }

    [Fact]
    public async Task An_answer_that_arrives_after_lookups_were_turned_off_is_not_used_and_nothing_follows_it()
    {
        using var run = _lookups.Scope().Begin();
        var answer = new TaskCompletionSource<int>();
        var pending = run.AskAsync(_ => answer.Task);
        _blocked = "Off.";
        answer.SetResult(1);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);

        _blocked = null;   // on again: the run that was ended stays ended
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run.AskAsync(_ => Task.FromResult(2)));
    }

    [Fact]
    public async Task Cancelling_ends_the_running_requests_of_every_scope_but_not_later_ones()
    {
        using var one = _lookups.Scope().Begin();
        using var two = _lookups.Scope().Begin();
        var pending = one.AskAsync(ct => Task.Delay(Timeout.Infinite, ct).ContinueWith(_ => 1, CancellationToken.None));
        _lookups.CancelAll();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.True(two.Token.IsCancellationRequested);

        using var later = _lookups.Scope().Begin();
        Assert.Equal(3, await later.AskAsync(_ => Task.FromResult(3)));
    }

    [Fact]
    public void A_newer_lookup_replaces_the_one_before()
    {
        var scope = _lookups.Scope();
        using var first = scope.Begin();
        using var second = scope.Begin();
        Assert.True(first.Token.IsCancellationRequested);
        Assert.Equal((false, true), (first.IsLatest, second.IsLatest));
        first.Dispose();
        scope.Cancel();
        scope.Cancel();
        Assert.False(second.IsLatest);
    }

    private readonly List<string> _asked = [];
    private readonly Dictionary<string, TaskCompletionSource<ScShipSpecs?>> _answers = [];

    private ScShipSpecsViewModel Card() => new((ship, _) =>
    {
        _asked.Add(ship);
        return (_answers[ship] = new()).Task;
    }, _lookups);

    private static ScShipSpecs Ship(string name) => ScWikiClient.ParseVehicleResponse($$"""{"name":"{{name}}","role":"Cargo"}""")!;

    [Fact]
    public async Task Turning_lookups_on_looks_up_the_ship_the_player_is_in_and_turning_them_off_clears_it()
    {
        _blocked = "Off.";
        var card = Card();
        await card.FollowAsync("CUTLASS", false);
        Assert.Equal(("Off.", 0), (card.Status, _asked.Count));

        _blocked = null;
        var lookup = card.FollowAsync("CUTLASS", false);
        _ = card.FollowAsync("CUTLASS", false);   // every tick
        Assert.Equal(["CUTLASS"], _asked);
        _answers["CUTLASS"].SetResult(Ship("Cutlass Black"));
        await lookup;
        Assert.Equal(["Role: Cargo"], card.Lines);
        Assert.Equal("Cutlass Black", card.Specs?.Name);

        _blocked = "Off.";
        await card.FollowAsync("CUTLASS", false);
        Assert.Empty(card.Lines);
        Assert.Null(card.Specs);
        Assert.Equal("Off.", card.Status);
    }

    [Fact]
    public async Task A_late_answer_never_shows_for_another_ship_mode_or_permission()
    {
        var card = Card();
        var found = 0;
        card.Found += () => found++;
        var old = card.FollowAsync("CUTLASS", false);
        var current = card.FollowAsync("TITAN", false);
        _answers["CUTLASS"].SetResult(Ship("Cutlass Black"));
        await old;
        Assert.Null(card.Specs);

        var sample = card.FollowAsync("TITAN", true);
        _answers["TITAN"].SetResult(Ship("Titan"));
        await Task.WhenAll(current, sample);
        Assert.Null(card.Specs);
        Assert.Equal("Developer mode: no lookups.", card.Status);

        var off = card.FollowAsync("TITAN", false);
        _blocked = "Off.";
        _answers["TITAN"].SetResult(Ship("Titan"));
        await off;
        Assert.Equal((null, "Off.", 0), (card.Specs, card.Status, found));
    }
}
