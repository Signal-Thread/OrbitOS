using SignalThread.Internal;

namespace SignalThread.Orbit.GameLog;

/// <summary>Finds files in the game's folders whatever the case of their names, which differs between versions and matters on Linux.</summary>
public static class ScGameFolder
{
    /// <summary>The file or folder that <paramref name="names"/> lead to from <paramref name="folder"/>, or null when there is none or it can't be read.</summary>
    /// <param name="folder">Where to start, such as the LIVE folder.</param>
    /// <param name="names">One name per level: "user", "client", "0".</param>
    public static string? Find(string? folder, params string[] names)
    {
        ArgumentNullException.ThrowIfNull(names);
        foreach (var name in names)
        {
            if (folder is null) return null;
            var exact = Path.Combine(folder, name);
            if (Path.Exists(exact)) { folder = exact; continue; }
            try
            {
                folder = Directory.Exists(folder)
                    ? Directory.EnumerateFileSystemEntries(folder).FirstOrDefault(p => string.Equals(Path.GetFileName(p), name, StringComparison.OrdinalIgnoreCase))
                    : null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { LibraryFaults.Report("Star Citizen: look in the game folder", ex); return null; }
        }
        return folder;
    }
}
