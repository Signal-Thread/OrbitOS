using Nexus.Core.Secrets;

namespace OrbitOS.App.Tests;

/// <summary>A credential store in memory, whose state (locked, missing, failing) the test sets.</summary>
internal sealed class FakeSecretStore : ISecretStore
{
    public Dictionary<string, string> Values { get; } = [];

    /// <summary>What every call ends with; <see cref="SecretOutcome.Ok"/> to work normally.</summary>
    public SecretOutcome State { get; set; } = SecretOutcome.Ok;

    /// <summary>The keyring is locked, and the player types its password when asked.</summary>
    public bool UnlocksWhenAsked { get; set; }

    /// <summary>What a write of this name ends with instead.</summary>
    public Dictionary<string, SecretOutcome> FailingWrites { get; } = [];

    public List<string> Calls { get; } = [];

    /// <summary>Runs inside every call that may ask the player, where a real keyring waits for its password.</summary>
    public Action? WhileAsking { get; set; }

    public string Description => "the fake store";

    public bool IsEncrypted => true;

    private SecretOutcome Open(string call, bool mayPrompt)
    {
        Calls.Add(call);
        if (mayPrompt) WhileAsking?.Invoke();
        if (mayPrompt && UnlocksWhenAsked) State = SecretOutcome.Ok;
        return State;
    }

    public SecretReadResult Read(string name, bool mayPrompt = false)
        => Open("read " + name, mayPrompt) is var state and not SecretOutcome.Ok ? SecretReadResult.Unavailable(state)
            : Values.TryGetValue(name, out var value) ? SecretReadResult.Found(value) : SecretReadResult.Absent;

    public SecretOutcome TryWrite(string name, string value, bool mayPrompt = false, bool allowUnencrypted = false)
    {
        if (Open("write " + name, mayPrompt) is var state and not SecretOutcome.Ok) return state;
        if (FailingWrites.TryGetValue(name, out var outcome) && !(outcome == SecretOutcome.WouldBeUnencrypted && allowUnencrypted)) return outcome;
        Values[name] = value;
        return SecretOutcome.Ok;
    }

    public SecretOutcome TryDelete(string name, bool mayPrompt = false)
    {
        if (Open("delete " + name, mayPrompt) is var state and not SecretOutcome.Ok) return state;
        Values.Remove(name);
        return SecretOutcome.Ok;
    }
}
