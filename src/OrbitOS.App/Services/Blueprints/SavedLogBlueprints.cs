using Nexus.Core.Telemetry;
using SignalThread.Orbit.GameLog;

namespace OrbitOS.App.Services.Blueprints;

/// <summary>What the logs of earlier sessions say was received.</summary>
/// <param name="Blueprints">The blueprints, and when they were received.</param>
/// <param name="ReadUpTo">Logs up to this time need not be read again; null when none was read.</param>
public sealed record SavedLogResult(IReadOnlyList<(string Name, DateTimeOffset At)> Blueprints, DateTimeOffset? ReadUpTo);

/// <summary>
/// Finds received blueprints in the logs the game keeps of earlier sessions (<c>logbackups</c>, next to Game.log), for
/// what was earned before OrbitOS was installed or while it was not running.
/// </summary>
public static class SavedLogBlueprints
{
    /// <summary>The test channels have their own characters, so what is received there says nothing about the live game.</summary>
    private static readonly string[] LiveChannels = ["LIVE", "HOTFIX"];

    /// <summary>Whether a Game.log belongs to a test channel (PTU, EPTU, TECH-PREVIEW).</summary>
    public static bool IsTestChannel(string logPath)
        => Path.GetFileName(Path.GetDirectoryName(logPath)) is { } folder
            && GameLogPaths.Channels.Contains(folder, StringComparer.OrdinalIgnoreCase)
            && !LiveChannels.Contains(folder, StringComparer.OrdinalIgnoreCase);

    /// <summary>Reads the saved logs next to <paramref name="logPath"/> that are newer than <paramref name="after"/>. Not on the UI thread.</summary>
    public static SavedLogResult Read(string logPath, DateTimeOffset? after, CancellationToken ct = default)
    {
        var found = new List<(string, DateTimeOffset)>();
        var readUpTo = after;
        var folder = new DirectoryInfo(Path.Combine(Path.GetDirectoryName(logPath) ?? "", "logbackups"));
        if (IsTestChannel(logPath) || !folder.Exists) return new([], after);
        var complete = true;
        foreach (var file in folder.EnumerateFiles("*.log").Where(f => after is null || f.LastWriteTimeUtc > after.Value.UtcDateTime).OrderBy(f => f.LastWriteTimeUtc))
        {
            if (ct.IsCancellationRequested) break;
            try
            {
                found.AddRange(ReadFile(file.FullName, ct));
                if (complete && !ct.IsCancellationRequested) readUpTo = new DateTimeOffset(file.LastWriteTimeUtc);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                complete = false;   // read it, and those after it, next time
                Failures.Report("Blueprints: read a saved log", ex);
            }
        }
        return new(found, readUpTo);
    }

    private static List<(string, DateTimeOffset)> ReadFile(string path, CancellationToken ct)
    {
        var parser = new GameLogParser();
        var found = new List<(string, DateTimeOffset)>();
        using var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        while (!ct.IsCancellationRequested && reader.ReadLine() is { } line)
        {
            // Only these lines go through the parser: a year of logs can be gigabytes.
            if (line.Contains("Received Blueprint: ", StringComparison.Ordinal))
                found.AddRange(parser.Feed(line).OfType<BlueprintReceived>().Select(b => (b.Blueprint, b.Timestamp)));
        }
        return found;
    }
}
