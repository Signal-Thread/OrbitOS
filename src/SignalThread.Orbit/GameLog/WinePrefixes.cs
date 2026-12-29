using SignalThread.Internal;

namespace SignalThread.Orbit.GameLog;

/// <summary>
/// Where Star Citizen may be on Linux: in a Wine or Proton prefix, a folder with a <c>drive_c</c>. Looks only in the
/// places the usual launchers use, one level deep, never through the whole disk.
/// </summary>
internal static class WinePrefixes
{
    private const string Data = ".local/share", Sandboxes = ".var/app";

    /// <summary>One prefix each, under the home folder. The first two are what the Star Citizen Linux Users Group's own installers use.</summary>
    private static readonly string[] Prefixes =
    [
        "Games/star-citizen",
        $"{Sandboxes}/io.github.mactan_sc.RSILauncher/data/prefix",
        ".wine",
    ];

    /// <summary>Folders with a prefix per game.</summary>
    private static readonly string[] Collections =
    [
        "Games", "Games/umu",                                   // Lutris, umu
        "Games/Heroic/Prefixes", "Games/Heroic/Prefixes/default",
        $"{Data}/bottles/bottles", $"{Sandboxes}/com.usebottles.bottles/data/bottles/bottles",
        $"{Data}/Steam/steamapps/compatdata", ".steam/steam/steamapps/compatdata",
        $"{Sandboxes}/com.valvesoftware.Steam/{Data}/Steam/steamapps/compatdata",
    ];

    /// <summary>The prefixes that exist.</summary>
    /// <param name="home">The home folder.</param>
    /// <param name="active"><c>WINEPREFIX</c>, if it is set.</param>
    public static IEnumerable<string> Find(string home, string? active)
    {
        var folders = new List<string>();
        if (!string.IsNullOrWhiteSpace(active)) folders.Add(active);
        if (home.Length > 0)
        {
            folders.AddRange(Prefixes.Select(p => Path.Combine(home, p)));
            folders.AddRange(Collections.SelectMany(c => Folders(Path.Combine(home, c))));
        }
        return folders.Select(AsPrefix).OfType<string>().Distinct(StringComparer.Ordinal);
    }

    /// <summary>The folder itself when it is a prefix, or the one Proton puts in it (<c>pfx</c>); null when it is neither.</summary>
    public static string? AsPrefix(string folder)
        => new[] { folder, Path.Combine(folder, "pfx") }.FirstOrDefault(f => Directory.Exists(Path.Combine(f, "drive_c")));

    /// <summary>The launcher's logs in a prefix, one for each of its Windows users.</summary>
    public static IEnumerable<string> LauncherLogs(string prefix)
        => Folders(Path.Combine(prefix, "drive_c", "users")).Select(u => Path.Combine(u, "AppData", "Roaming", "rsilauncher", "logs", "log.log"));

    /// <summary>Where a Windows path of the prefix is on this computer; null for a drive it does not have.</summary>
    public static string? ToLinuxPath(string prefix, string windowsPath)
    {
        if (windowsPath.Length < 3 || windowsPath[1] != ':') return null;
        var drive = char.ToLowerInvariant(windowsPath[0]);
        var root = Path.Combine(prefix, "dosdevices", $"{drive}:");
        if (drive == 'c') root = Path.Combine(prefix, "drive_c");
        else if (!Directory.Exists(root)) return null;
        return Path.Combine([root, .. windowsPath[3..].Split('\\', '/')]);
    }

    private static IReadOnlyList<string> Folders(string parent)
    {
        try { return Directory.Exists(parent) ? Directory.GetDirectories(parent) : []; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { LibraryFaults.Report("Game.log: find the game", ex); return []; }
    }
}
