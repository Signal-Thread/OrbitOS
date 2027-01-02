using System.Text.RegularExpressions;
using SignalThread.Internal;

namespace SignalThread.Orbit.GameLog;

/// <summary>
/// Finds Star Citizen's Game.log. Order: the <see cref="OverrideEnvVar"/> variable (a file or a channel folder),
/// then install folders named in the RSI Launcher's own log, then common install locations on every fixed drive.
/// On Linux the same places are looked for in the Wine and Proton prefixes of the usual launchers.
/// When several channels exist (LIVE, PTU, ...) the most recently written Game.log wins.
/// </summary>
public static class GameLogPaths
{
    /// <summary>Set to a Game.log path or the folder holding it to skip detection.</summary>
    public const string OverrideEnvVar = "STARCITIZEN_GAMELOG";

    /// <summary>Channel folders the launcher installs side by side.</summary>
    public static readonly IReadOnlyList<string> Channels = ["LIVE", "PTU", "EPTU", "TECH-PREVIEW", "HOTFIX"];

    private static readonly string[] CommonRoots =
    [
        @"Program Files\Roberts Space Industries\StarCitizen",
        @"Roberts Space Industries\StarCitizen",
        @"Games\Roberts Space Industries\StarCitizen",
        @"StarCitizen",
        @"Games\StarCitizen",
    ];

    // No second colon in a path: the launcher also lists folders as "G:\RSI,G:\RSI\StarCitizen", and that is two of them.
    private static readonly Regex LauncherPath = new(
        @"(?<p>[A-Za-z]:[\\/][^""'\r\n:]*?StarCitizen)(?=[\\/](?:LIVE|PTU|EPTU|TECH-PREVIEW|HOTFIX)\b|[""'\s,)\]]|$)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>The Game.log to follow, or null when none was found.</summary>
    public static string? Resolve() => Newest(Candidates());

    /// <summary>Every place a Game.log might be, best guesses first. Paths may not exist.</summary>
    public static IEnumerable<string> Candidates()
    {
        var env = Environment.GetEnvironmentVariable(OverrideEnvVar);
        if (!string.IsNullOrWhiteSpace(env))
        {
            yield return Directory.Exists(env) ? Path.Combine(env, FileName) : env;
            yield break;
        }

        var roots = OperatingSystem.IsWindows() ? LauncherInstallRoots().Concat(DriveRoots())
            : WinePrefixes.Find(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Environment.GetEnvironmentVariable("WINEPREFIX")).SelectMany(RootsIn);
        foreach (var log in roots.Distinct(StringComparer.OrdinalIgnoreCase).SelectMany(LogsIn)) yield return log;
    }

    /// <summary>
    /// The Game.log to follow for what the player chose: the log itself, the folder of a channel (LIVE), of the game, of the
    /// launcher's games, or a Wine prefix. The most recently written one wins, so a chosen game folder follows the player from
    /// LIVE to PTU. A channel folder without a log gives the path where the game will write it. Null when it is none of these.
    /// </summary>
    /// <param name="choice">A file or a folder. Blank: detect it, as <see cref="Resolve()"/>.</param>
    public static string? Resolve(string? choice)
    {
        if (string.IsNullOrWhiteSpace(choice)) return Resolve();
        choice = choice.Trim();
        if (!Directory.Exists(choice))
            return File.Exists(choice) || string.Equals(Path.GetExtension(choice), ".log", StringComparison.OrdinalIgnoreCase) ? choice : null;

        var here = Path.Combine(choice, FileName);
        if (File.Exists(here)) return here;
        string[] roots = [choice, Path.Combine(choice, "StarCitizen"), .. WinePrefixes.AsPrefix(choice) is { } prefix ? RootsIn(prefix) : []];
        return Newest(roots.SelectMany(LogsIn))
            ?? (Channels.Contains(Path.GetFileName(Path.TrimEndingDirectorySeparator(choice)), StringComparer.OrdinalIgnoreCase) ? here : null);
    }

    private const string FileName = "Game.log";

    private static string? Newest(IEnumerable<string> logs) => logs.Where(File.Exists).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();

    private static IEnumerable<string> LogsIn(string root) => Channels.Select(channel => Path.Combine(root, channel, FileName));

    /// <summary>Where the game may be in a Wine prefix.</summary>
    internal static IEnumerable<string> RootsIn(string prefix)
        => WinePrefixes.LauncherLogs(prefix).SelectMany(RootsInLauncherLog).Select(path => WinePrefixes.ToLinuxPath(prefix, path)).OfType<string>()
            .Concat(CommonRoots.Select(r => Path.Combine([prefix, "drive_c", .. r.Split('\\')])));

    /// <summary>StarCitizen folders mentioned in <c>%APPDATA%\rsilauncher\logs\log.log</c>.</summary>
    internal static IEnumerable<string> LauncherInstallRoots()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return string.IsNullOrEmpty(appData) ? [] : RootsInLauncherLog(Path.Combine(appData, "rsilauncher", "logs", "log.log"));
    }

    private static IReadOnlyList<string> RootsInLauncherLog(string log)
    {
        try
        {
            return File.Exists(log) ? ParseLauncherLog(File.ReadAllText(log)) : [];
        }
        catch (IOException ex) { LibraryFaults.Report("Game.log: find the game", ex); return []; }
        catch (UnauthorizedAccessException ex) { LibraryFaults.Report("Game.log: find the game", ex); return []; }
    }

    /// <summary>Pulls <c>X:\...\StarCitizen</c> folders out of the launcher log's text, newest mention first.</summary>
    internal static IReadOnlyList<string> ParseLauncherLog(string text)
        => LauncherPath.Matches(text).Select(m => m.Groups["p"].Value.Replace("\\\\", "\\").TrimEnd('\\', '/'))
            .Reverse().Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    private static IEnumerable<string> DriveRoots()
    {
        if (!OperatingSystem.IsWindows()) yield break;
        DriveInfo[] drives;
        try { drives = DriveInfo.GetDrives(); } catch (IOException ex) { LibraryFaults.Report("Game.log: find the game", ex); yield break; }
        foreach (var d in drives)
        {
            if (d.DriveType != DriveType.Fixed) continue;
            foreach (var r in CommonRoots) yield return Path.Combine(d.RootDirectory.FullName, r);
        }
    }
}
