using Nexus.Core.Telemetry;
using OrbitOS.App.Settings;
using SignalThread.Orbit.GameLog;
using SignalThread.Orbit.Telemetry;

namespace OrbitOS.App.Services;

/// <summary>Where the game's telemetry listens and which passphrase it wants: from Settings, else from the game's own files.</summary>
internal static class GameConnection
{
    /// <summary>The passphrase last sent to the game, so crash reports can scrub it. Null: none.</summary>
    public static volatile string? LastPassphrase;

    /// <summary>
    /// Asked before every connection attempt (thread pool): the passphrase in the game profile when that is
    /// on and found, else the one pasted in Settings. Re-reading the profile each time picks up a passphrase
    /// the player regenerated in game.
    /// </summary>
    public static ScTelemetryPassphrase? Passphrase(OrbitOSSettings settings)
    {
        ScTelemetryPassphrase? found = null;
        if (settings.ReadPassphraseFromGame)
        {
            try { found = ScPassphraseLocator.Find(ChannelRoots(settings)); }
            catch (Exception ex)
            {
                // The type only: the message could quote the file, and the file holds the passphrase.
                Failures.Report("Star Citizen: read passphrase", new InvalidOperationException(ex.GetType().Name), FailureClassifier.Classify(ex));
            }
        }
        found ??= ScTelemetryPassphrase.Parse(settings.TelemetryPassphrase);
        LastPassphrase = found?.Value;
        return found;
    }

    /// <summary>
    /// The telemetry port: the one set in Settings when changed from the default, else <c>grpc.client.server.port</c>
    /// from the game's <c>user.cfg</c>, else 2942.
    /// </summary>
    public static int Port(OrbitOSSettings settings)
        => settings.TelemetryPort != ScTelemetryProbe.DefaultPort
            ? settings.TelemetryPort
            : ActiveChannel(settings) is { } channel
                ? ScUserConfig.ReadPort([channel]) ?? ScTelemetryProbe.DefaultPort
                : ScTelemetryProbe.DefaultPort;

    /// <summary>
    /// The channel folder being played (the configured or newest Game.log's), or null. Only its <c>user.cfg</c>
    /// counts: another channel's port (an idle PTU, say) must not move the connection.
    /// </summary>
    private static string? ActiveChannel(OrbitOSSettings settings)
    {
        foreach (var log in new[] { GameLogPaths.Resolve(settings.GameLogPath), GameLogPaths.Resolve() })
        {
            if (string.IsNullOrWhiteSpace(log)) continue;
            var dir = Directory.Exists(log) ? log : Path.GetDirectoryName(log);
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) return dir;
        }
        return null;
    }

    /// <summary>The channel folders (LIVE, PTU...) whose profiles may hold the passphrase: where Game.log lives.</summary>
    private static IEnumerable<string> ChannelRoots(OrbitOSSettings settings)
    {
        var logs = new List<string>();
        if (GameLogPaths.Resolve(settings.GameLogPath) is { } chosen) logs.Add(chosen);
        if (GameLogPaths.Resolve() is { } resolved) logs.Add(resolved);
        logs.AddRange(GameLogPaths.Candidates());
        foreach (var log in logs)
        {
            var dir = Directory.Exists(log) ? log : Path.GetDirectoryName(log);
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) yield return dir;
        }
    }
}
