using Nexus.Core.Secrets;

/// <summary>An empty credential store, so that the screenshots never touch the player's.</summary>
internal sealed class NoSecrets : ISecretStore
{
    public string Description => "nowhere";
    public bool IsEncrypted => true;
    public SecretReadResult Read(string name, bool mayPrompt = false) => SecretReadResult.Absent;
    public SecretOutcome TryWrite(string name, string value, bool mayPrompt = false, bool allowUnencrypted = false) => SecretOutcome.NotAvailable;
    public SecretOutcome TryDelete(string name, bool mayPrompt = false) => SecretOutcome.Ok;
}
