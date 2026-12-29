namespace OrbitOS.App.Services;

/// <summary>
/// The one place that decides whether a lookup may leave this PC. It asks for the player's permission before every
/// request, and again before an answer is used, and it ends the requests that are running when the permission or the
/// session ends. A card asks through a <see cref="LookupScope"/>, one for each thing it can have running once.
/// UI thread only.
/// </summary>
/// <param name="blocked">Why nothing may be looked up right now, for the player to read, or null. Asked each time.</param>
public sealed class OnlineLookups(Func<string?> blocked)
{
    private CancellationTokenSource _period = new();

    /// <summary>Why nothing may be looked up right now, or null.</summary>
    public string? Blocked => blocked();

    /// <summary>What to tell the player about a lookup that was ended before it was done.</summary>
    public string Stopped => Blocked ?? "The lookup was stopped. Try again.";

    internal CancellationToken Period => _period.Token;

    /// <summary>For one kind of lookup, of which only the latest counts.</summary>
    public LookupScope Scope() => new(this);

    /// <summary>Ends every lookup that is running: the player took the permission back, or the session ended.</summary>
    public void CancelAll()
    {
        var ended = _period;
        _period = new CancellationTokenSource();
        ended.Cancel();
        ended.Dispose();
    }
}

/// <summary>One kind of lookup on a card. Starting it again ends the one before.</summary>
public sealed class LookupScope
{
    private readonly OnlineLookups _lookups;
    private LookupRun? _latest;

    internal LookupScope(OnlineLookups lookups) => _lookups = lookups;

    /// <summary>Starts a lookup that replaces the one before. Dispose it when it is done.</summary>
    public LookupRun Begin()
    {
        Cancel();
        return _latest = new LookupRun(this, _lookups);
    }

    /// <summary>Ends the lookup, if one is running; its answer is not wanted any more.</summary>
    public void Cancel()
    {
        var ended = _latest;
        _latest = null;   // first, since what waits for the run may continue at once
        ended?.End();
    }

    internal bool IsLatest(LookupRun run) => ReferenceEquals(_latest, run);
}

/// <summary>One lookup, which may take several requests.</summary>
public sealed class LookupRun : IDisposable
{
    private readonly LookupScope _scope;
    private readonly OnlineLookups _lookups;
    private readonly CancellationTokenSource _end;
    private bool _disposed;

    internal LookupRun(LookupScope scope, OnlineLookups lookups)
    {
        (_scope, _lookups) = (scope, lookups);
        _end = CancellationTokenSource.CreateLinkedTokenSource(lookups.Period);
        Token = _end.Token;
    }

    /// <summary>Cancelled when the lookup is replaced, no longer wanted or no longer allowed.</summary>
    public CancellationToken Token { get; }

    /// <summary>False once another lookup took this one's place or nobody wants it: then it must not touch the card.</summary>
    public bool IsLatest => _scope.IsLatest(this);

    /// <summary>Makes one request, if that is still allowed, and returns its answer, if that is still wanted.</summary>
    /// <exception cref="OperationCanceledException"><see cref="Token"/> is cancelled: the lookup ended.</exception>
    public async Task<T> AskAsync<T>(Func<CancellationToken, Task<T>> request)
    {
        ThrowIfEnded();
        var answer = await request(Token).ConfigureAwait(true);
        ThrowIfEnded();
        return answer;
    }

    private void ThrowIfEnded()
    {
        if (_lookups.Blocked is not null) End();
        Token.ThrowIfCancellationRequested();
    }

    internal void End()
    {
        if (!_disposed) _end.Cancel();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _disposed = true;
        _end.Dispose();
    }
}
