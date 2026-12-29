using OrbitOS.App.Settings;

namespace OrbitOS.App.Services.Blueprints;

/// <summary>
/// The blueprints the player has, kept in the settings file on this PC. UI thread only. Nothing here is ever sent, and it
/// must never change what is.
/// </summary>
/// <param name="entries">The saved list, changed in place.</param>
/// <param name="save">Saves it.</param>
public sealed class OwnedBlueprints(List<OwnedBlueprint> entries, Action save)
{
    /// <summary>Raised after the list changed.</summary>
    public event Action? Changed;

    /// <summary>The names, in alphabetical order.</summary>
    public IReadOnlyList<string> Names => entries.Where(e => e.RemovedAt is null).Select(e => e.Name).Order(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>Whether the player has it.</summary>
    public bool Has(string name) => Find(name) is { RemovedAt: null };

    /// <summary>Whether the player has it, or took it off the list.</summary>
    internal bool Knows(string name) => Find(name) is not null;

    /// <summary>The player says they have it, or don't.</summary>
    public void Set(string name, bool have, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(name) || have == Has(name)) return;
        if (have) Put(name);
        else Find(name)!.RemovedAt = now;
        Commit();
    }

    /// <summary>
    /// Game.log says these were received. One the player took off the list after that stays off: the same line is read
    /// again at every start.
    /// </summary>
    public void Received(IEnumerable<(string Name, DateTimeOffset At)> blueprints)
    {
        var changed = false;
        foreach (var (name, at) in blueprints)
        {
            if (string.IsNullOrWhiteSpace(name) || Has(name) || Find(name) is { RemovedAt: { } removed } && at <= removed) continue;
            Put(name);
            changed = true;
        }
        if (changed) Commit();
    }

    private OwnedBlueprint? Find(string name) => entries.Find(e => SameName(e.Name, name));

    private void Put(string name)
    {
        if (Find(name) is { } entry) entry.RemovedAt = null;
        else entries.Add(new OwnedBlueprint { Name = name.Trim() });
    }

    private void Commit()
    {
        save();
        Changed?.Invoke();
    }

    /// <summary>Whether two names are the same: the game and the Wiki may differ in quote style, spacing and capitals.</summary>
    public static bool SameName(string a, string b) => string.Equals(Key(a), Key(b), StringComparison.OrdinalIgnoreCase);

    private static string Key(string name)
        => string.Join(' ', name.Replace('“', '"').Replace('”', '"').Replace('’', '\'').Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
