using System.Text.Json;
using Nexus.Core.Secrets;
using Nexus.Core.Settings;
using Nexus.Core.Telemetry;

namespace OrbitOS.App.Settings;

/// <summary>
/// The passphrase and the UEX keys the player entered. They are kept in the computer's credential store; the live
/// <see cref="OrbitOSSettings"/> only hold them in memory, where the rest of the app reads them. This class fills those
/// in, moves the ones an older version left in the settings file, and stores what the player changes.
/// </summary>
/// <remarks>
/// Call everything on the UI thread. The store is asked on the thread pool, because it may take seconds, and the file is
/// migrated from a copy, because the live settings change on the UI thread meanwhile.
/// </remarks>
/// <param name="live">The settings the app runs on.</param>
/// <param name="file">Their file.</param>
/// <param name="vault">The credential store.</param>
public sealed class AppSecrets(OrbitOSSettings live, OrbitOSSettingsStore file, ISecretStore vault)
{
    private const string BackupArea = "Settings: keys in the backup";

    /// <summary>One secret: its name in the store, where an older version kept it, and where it is read from.</summary>
    private sealed record Slot(string Label, LegacySecret<OrbitOSSettings> InFile, Action<OrbitOSSettings, string> PutInFile, Func<OrbitOSSettings, string?> Get,
        Action<OrbitOSSettings, string?> Set, Action<OrbitOSSettings, bool> SetUnreadable, Func<SettingsDraft, string?> Wanted, Func<SecretEdits, bool> Edited)
    {
        public string Name => InFile.Name;
    }

    private static readonly Slot[] Slots =
    [
        new("the telemetry passphrase",
            new("telemetry-passphrase", nameof(OrbitOSSettings.TelemetryPassphrase), s => s.PassphraseInFile, s => s.PassphraseInFile = null), (s, v) => s.PassphraseInFile = v,
            s => s.TelemetryPassphrase, (s, v) => s.TelemetryPassphrase = v, (s, no) => s.PassphraseUnreadable = no, d => d.TelemetryPassphrase, e => e.Passphrase),
        new("the UEX app token",
            new("uex-app-token", "UexTradeLog.AppToken", s => s.UexTradeLog.AppTokenInFile, s => s.UexTradeLog.AppTokenInFile = null), (s, v) => s.UexTradeLog.AppTokenInFile = v,
            s => s.UexTradeLog.AppToken, (s, v) => s.UexTradeLog.AppToken = v, (s, no) => s.UexTradeLog.AppTokenUnreadable = no, d => d.UexAppToken, e => e.UexAppToken),
        new("the UEX secret key",
            new("uex-secret-key", "UexTradeLog.SecretKey", s => s.UexTradeLog.SecretKeyInFile, s => s.UexTradeLog.SecretKeyInFile = null), (s, v) => s.UexTradeLog.SecretKeyInFile = v,
            s => s.UexTradeLog.SecretKey, (s, v) => s.UexTradeLog.SecretKey = v, (s, no) => s.UexTradeLog.SecretKeyUnreadable = no, d => d.UexSecretKey, e => e.UexSecretKey),
    ];

    /// <summary>The names in the store. The Windows uninstaller deletes them, so it has to know every one.</summary>
    internal static IEnumerable<string> Names => Slots.Select(s => s.Name);

    private static readonly LegacySecret<OrbitOSSettings>[] InFile = [.. Slots.Select(s => s.InFile)];

    // What is stored now, as far as is known. Not the live value: that is emptied at once when the player removes a key,
    // and a removal that failed has to be tried again.
    private readonly Dictionary<string, string?> _stored = [];
    private readonly Dictionary<string, SecretOutcome> _problems = [];
    // The player removed or replaced these since the start, so an old copy of them is of no use.
    private readonly HashSet<string> _givenUp = [];
    // Removed by the player, though the store may still have them: reading the store again must not bring them back.
    private readonly HashSet<string> _removed = [];
    private string[] _backupChoice = [];
    private bool _conflict;
    private bool _cleanUp;
    private StaleCopyCleanup _oldCopies = StaleCopyCleanup.Clean;

    // The store is asked for one thing at a time: each step relies on what the one before it found.
    private readonly SemaphoreSlim _turn = new(1, 1);

    /// <summary>The store was asked at least once. Until then the live settings hold no secret.</summary>
    public bool IsLoaded { get; private set; }

    /// <summary>Where the secrets are, for the settings page.</summary>
    public string Storage { get; private set; } = "";

    /// <summary>Whether that place encrypts them.</summary>
    public bool IsEncrypted { get; private set; } = true;

    /// <summary>
    /// The settings file was damaged and its backup still held keys, which may be old ones, or the file holds other keys
    /// than the store (<see cref="FileDiffersFromStore"/>). The player has to say whether to use them
    /// (<see cref="ResolveBackupAsync"/>); until then no setting can be saved.
    /// </summary>
    public bool NeedsBackupChoice => _backupChoice.Length > 0;

    /// <summary>The choice is between the keys in the settings file and the stored ones, not about a backup.</summary>
    public bool FileDiffersFromStore => NeedsBackupChoice && _conflict;

    /// <summary>A damaged copy of the settings file is still there and may hold a key nobody stored since (<see cref="DeleteOldCopiesAsync"/>).</summary>
    public bool OldCopyMayHoldKeys => _oldCopies == StaleCopyCleanup.Incomplete;

    /// <summary>Why some secret can't be read or moved out of the settings file; <see cref="SecretOutcome.Ok"/> when all is well.</summary>
    public SecretOutcome Problem => _problems.Values.FirstOrDefault();

    /// <summary>What is wrong, for the settings page; "" when nothing is.</summary>
    public string Notice
    {
        get
        {
            if (FileDiffersFromStore)
                return $"The settings file holds {Labels(_backupChoice)}, but others are stored in {Storage}. An older settings file was put back, or an older version of OrbitOS saved newer keys. "
                    + "Use the ones in the settings file, or keep the stored ones? Until you choose, no setting can be saved."
                    + (Problem == SecretOutcome.Ok ? "" : " " + Explain(Problem));
            if (NeedsBackupChoice)
                return $"The settings file was damaged, so OrbitOS uses its backup. That still holds {Labels(_backupChoice)}, maybe not the latest. "
                    + "Use them, or forget them and enter them again? Until you choose, no setting can be saved."
                    + (Problem is SecretOutcome.Ok or SecretOutcome.Failed ? "" : " " + Explain(Problem));
            if (Problem == SecretOutcome.Ok)
                return OldCopyMayHoldKeys
                    ? "An old, damaged copy of the settings file may still hold your passphrase or keys as readable text. OrbitOS kept it in case you need them. It is next to the settings file, with \"corrupt\" in its name."
                    : "";
            var inFile = Slots.Where(s => _problems.ContainsKey(s.Name) && _stored.ContainsKey(s.Name)).Select(s => s.Name).ToArray();
            return Explain(Problem) + (inFile.Length > 0
                ? $" For now {Labels(inFile)} stay readable in the settings file."
                : $" OrbitOS can't tell whether you saved {Labels([.. _problems.Keys])}.");
        }
    }

    /// <summary>Raised on the UI thread after <see cref="IsLoaded"/>, <see cref="Notice"/> or the live secrets changed.</summary>
    public event Action? Changed;

    /// <summary>Reads the secrets, and moves any that are still in the settings file. Never asks the player anything.</summary>
    public Task LoadAsync() => LoadAsync(mayPrompt: false);

    /// <summary>Tries again after the player asked for it, so the desktop may ask them to unlock the keyring.</summary>
    public Task UnlockAsync() => LoadAsync(mayPrompt: true);

    /// <summary>Deletes a damaged key file, which the player agreed to, and reads again. False: it is not damaged, or could not be deleted.</summary>
    public async Task<bool> ResetDamagedFileAsync()
    {
        var done = false;
        await InTurnAsync(async () => done = await Task.Run(vault.ResetDamagedFile) == SecretOutcome.Ok);
        await LoadAsync();
        return done;
    }

    /// <summary>The player's answer to <see cref="NeedsBackupChoice"/>.</summary>
    /// <param name="use">
    /// Use the keys in the file: from a backup unless the store has others, and instead of the stored ones when
    /// <see cref="FileDiffersFromStore"/>. False: forget them.
    /// </param>
    public Task ResolveBackupAsync(bool use) => InTurnAsync(async () =>
    {
        if (!NeedsBackupChoice) return;
        // From the disk again: the live settings no longer hold what the choice is about.
        await FetchAsync(LoadWithoutGivenUp, mayPrompt: true, use ? BackupSecretRecovery.RestoreWhenAbsent : BackupSecretRecovery.DiscardWhenAbsent,
            use ? SecretConflictChoice.UseFile : SecretConflictChoice.KeepStored);
        // Nothing could be saved until now, so what changed since the start is only in memory.
        if (NeedsBackupChoice || !file.TrySave(live)) return;
        _cleanUp = true;
        CleanUpOldCopies();
        Changed?.Invoke();
    });

    /// <summary>The settings on disk, but a key the player replaced or removed since must not come back from them.</summary>
    private OrbitOSSettings LoadWithoutGivenUp()
    {
        var settings = file.Load();
        foreach (var slot in Slots.Where(s => _givenUp.Contains(s.Name) || _removed.Contains(s.Name))) slot.InFile.Clear(settings);
        return settings;
    }

    /// <summary>Deletes the damaged copies of the settings file, which the player agreed to (<see cref="OldCopyMayHoldKeys"/>).</summary>
    public Task DeleteOldCopiesAsync() => InTurnAsync(async () =>
    {
        _oldCopies = await Task.Run(() => file.ScrubStaleCopies(Paths, Paths));
        Changed?.Invoke();
    });

    /// <summary>
    /// Stores the secrets <paramref name="draft"/> changes and removes the ones it empties. Only for something the
    /// player just asked for: the desktop may ask them to unlock the keyring. Anything but <see cref="SecretOutcome.Ok"/>:
    /// one was not stored. Those before it are, and calling again does the rest.
    /// </summary>
    /// <param name="draft">The settings wanted.</param>
    /// <param name="allowUnencrypted">The player agreed to a plain file, after <see cref="SecretOutcome.WouldBeUnencrypted"/>.</param>
    /// <param name="edits">What the player edited. An unreadable key they emptied is removed too, though it can't be seen in <paramref name="draft"/>.</param>
    public async Task<SecretOutcome> TryStoreAsync(SettingsDraft draft, bool allowUnencrypted, SecretEdits edits = default)
    {
        // Decided now, not when it is this one's turn: a key that is only being unlocked is no key the player removed.
        var changed = Slots.Where(s => s.Wanted(draft) != _stored.GetValueOrDefault(s.Name)
            || s.Edited(edits) && !_stored.ContainsKey(s.Name)).ToArray();
        foreach (var slot in Slots)
        {
            if (slot.Wanted(draft) is not null) _removed.Remove(slot.Name);
            else if (changed.Contains(slot)) _removed.Add(slot.Name);
        }
        if (changed.Length == 0) return SecretOutcome.Ok;

        var outcome = SecretOutcome.Ok;
        await InTurnAsync(async () =>
        {
            foreach (var slot in changed)
            {
                var wanted = slot.Wanted(draft);
                outcome = await Task.Run(() => wanted is null ? vault.TryDelete(slot.Name, mayPrompt: true)
                    : vault.TryWrite(slot.Name, wanted, mayPrompt: true, allowUnencrypted));
                if (outcome != SecretOutcome.Ok) return;
                // In use at once, as it will be after the next start, even if a later one fails: a page that showed it as
                // missing would remove it with the next save.
                Settle(slot, wanted, apply: true);
                _removed.Remove(slot.Name);
                _givenUp.Add(slot.Name);
                _cleanUp |= OldCopyMayHoldKeys;
            }
            await DescribeAsync();
        });
        return outcome;
    }

    /// <summary>Call after the settings file was written: removes what <see cref="TryStoreAsync"/> replaced from the old copies beside it.</summary>
    public void CleanUpOldCopies()
    {
        if (!_cleanUp) return;
        _oldCopies = file.ScrubStaleCopies(Paths,
            [.. Slots.Where(s => _givenUp.Contains(s.Name) || _stored.GetValueOrDefault(s.Name) is not null).Select(s => s.InFile.JsonPath)]);
        _cleanUp = _oldCopies == StaleCopyCleanup.NotMigrated;
    }

    private static string[] Paths => [.. InFile.Select(s => s.JsonPath)];

    private async Task InTurnAsync(Func<Task> step)
    {
        await _turn.WaitAsync();
        try { await step(); }
        finally { _turn.Release(); }
    }

    private Task LoadAsync(bool mayPrompt) => InTurnAsync(() => NeedsBackupChoice && !mayPrompt ? Task.CompletedTask : FetchAsync(Copy, mayPrompt));

    private OrbitOSSettings Copy() => JsonSerializer.Deserialize<OrbitOSSettings>(JsonSerializer.SerializeToUtf8Bytes(live))!;

    /// <param name="source">The settings to move the secrets out of; called on the UI thread.</param>
    private async Task FetchAsync(Func<OrbitOSSettings> source, bool mayPrompt,
        BackupSecretRecovery recovery = BackupSecretRecovery.RequireDecision, SecretConflictChoice conflicts = SecretConflictChoice.RequireDecision)
    {
        var from = source();
        var (migration, read) = await Task.Run(() =>
        {
            // Unlock first, on its own: one refusal is enough.
            foreach (var slot in mayPrompt ? Slots : [])
                if (vault.Read(slot.Name, mayPrompt: true).Status == SecretReadStatus.Unavailable) break;
            var moved = file.MigrateSecrets(from, vault, InFile, backupRecovery: recovery, conflicts: conflicts);
            return (moved, Slots.ToDictionary(s => s.Name, s => vault.Read(s.Name)));
        });

        _backupChoice = [.. migration.RecoveryRequired];
        _conflict = migration.Conflicts.Count > 0;
        _oldCopies = migration.StaleCopies;
        var rewrite = false;
        foreach (var slot in Slots)
        {
            var kept = NeedsBackupChoice || migration.Pending.GetValueOrDefault(slot.Name) is SecretOutcome.Ok ? null : slot.InFile.Get(from);
            if (kept is null)
            {
                rewrite |= slot.InFile.Get(live) is not null;
                var found = read[slot.Name];
                if (found.Status == SecretReadStatus.Unavailable) Fail(slot, found.Outcome);
                else Settle(slot, found.Value, apply: true);
            }
            else
            {
                // The store did not take it, so the file keeps it and it is used from there.
                slot.PutInFile(live, kept);
                slot.Set(live, _removed.Contains(slot.Name) ? null : kept);
                slot.SetUnreadable(live, false);
                _stored[slot.Name] = kept;
                _problems[slot.Name] = migration.Pending[slot.Name];
            }
        }
        if (NeedsBackupChoice)
            Failures.Prompt(BackupArea, (_conflict ? "The settings file holds other keys than the ones stored on this computer. " : "The settings file was damaged and its backup holds older keys. ")
                + "Open Settings to say whether to use them. Until then no setting can be saved.");
        else
        {
            UserPrompts.Clear(BackupArea);
            // A save while the store was being asked may have put them back.
            if (rewrite && file.TrySave(live)) CleanUpOldCopies();
        }
        IsLoaded = true;
        await DescribeAsync();
    }

    /// <summary>This is what the store holds now.</summary>
    private void Settle(Slot slot, string? value, bool apply = false)
    {
        _stored[slot.Name] = value;
        _problems.Remove(slot.Name);
        if (slot.InFile.Get(live) is not null)
        {
            slot.InFile.Clear(live);
            _cleanUp = true;
        }
        slot.SetUnreadable(live, false);
        if (apply) slot.Set(live, _removed.Contains(slot.Name) ? null : value);
    }

    private void Fail(Slot slot, SecretOutcome why)
    {
        _stored.Remove(slot.Name);
        _problems[slot.Name] = why;
        slot.InFile.Clear(live);
        slot.Set(live, null);
        slot.SetUnreadable(live, true);
    }

    private async Task DescribeAsync()
    {
        (Storage, IsEncrypted) = await Task.Run(() => (vault.Description, vault.IsEncrypted));
        Changed?.Invoke();
    }

    /// <summary>What went wrong and what the player can do about it.</summary>
    public static string Explain(SecretOutcome problem) => problem switch
    {
        SecretOutcome.Ok => "",
        SecretOutcome.Locked => "Your keyring is locked.",
        SecretOutcome.NotAvailable => "Your keyring is not running in this session.",
        SecretOutcome.WouldBeUnencrypted => "Your keyring is gone, and only an unencrypted file is left to keep keys in.",
        _ => "The place where OrbitOS keeps your keys did not work. The log has the details.",
    };

    private static string Labels(IReadOnlyCollection<string> names)
    {
        var labels = Slots.Where(s => names.Contains(s.Name)).Select(s => s.Label).ToArray();
        return labels.Length < 2 ? string.Concat(labels) : string.Join(", ", labels[..^1]) + " and " + labels[^1];
    }
}
