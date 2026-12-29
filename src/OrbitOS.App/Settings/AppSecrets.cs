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
    private sealed record Slot(string Label, LegacySecret<OrbitOSSettings> InFile, Func<OrbitOSSettings, string?> Get,
        Action<OrbitOSSettings, string?> Set, Action<OrbitOSSettings, bool> SetUnreadable, Func<SettingsDraft, string?> Wanted)
    {
        public string Name => InFile.Name;
    }

    private static readonly Slot[] Slots =
    [
        new("the telemetry passphrase",
            new("telemetry-passphrase", nameof(OrbitOSSettings.TelemetryPassphrase), s => s.PassphraseInFile, s => s.PassphraseInFile = null),
            s => s.TelemetryPassphrase, (s, v) => s.TelemetryPassphrase = v, (s, no) => s.PassphraseUnreadable = no, d => d.TelemetryPassphrase),
        new("the UEX app token",
            new("uex-app-token", "UexTradeLog.AppToken", s => s.UexTradeLog.AppTokenInFile, s => s.UexTradeLog.AppTokenInFile = null),
            s => s.UexTradeLog.AppToken, (s, v) => s.UexTradeLog.AppToken = v, (s, no) => s.UexTradeLog.AppTokenUnreadable = no, d => d.UexAppToken),
        new("the UEX secret key",
            new("uex-secret-key", "UexTradeLog.SecretKey", s => s.UexTradeLog.SecretKeyInFile, s => s.UexTradeLog.SecretKeyInFile = null),
            s => s.UexTradeLog.SecretKey, (s, v) => s.UexTradeLog.SecretKey = v, (s, no) => s.UexTradeLog.SecretKeyUnreadable = no, d => d.UexSecretKey),
    ];

    /// <summary>The names in the store. The Windows uninstaller deletes them, so it has to know every one.</summary>
    internal static IEnumerable<string> Names => Slots.Select(s => s.Name);

    private static readonly LegacySecret<OrbitOSSettings>[] InFile = [.. Slots.Select(s => s.InFile)];

    // What is stored now, as far as is known. Not the live value: that is emptied at once when the player removes a key,
    // and a removal that failed has to be tried again.
    private readonly Dictionary<string, string?> _stored = [];
    private readonly Dictionary<string, SecretOutcome> _problems = [];
    private string[] _backupChoice = [];
    private bool _cleanUp;

    /// <summary>The store was asked at least once. Until then the live settings hold no secret.</summary>
    public bool IsLoaded { get; private set; }

    /// <summary>Where the secrets are, for the settings page.</summary>
    public string Storage { get; private set; } = "";

    /// <summary>Whether that place encrypts them.</summary>
    public bool IsEncrypted { get; private set; } = true;

    /// <summary>
    /// The settings file was damaged and its backup still held keys, which may be old ones. The player has to say whether
    /// to use them (<see cref="ResolveBackupAsync"/>); until then no setting can be saved.
    /// </summary>
    public bool NeedsBackupChoice => _backupChoice.Length > 0;

    /// <summary>Why some secret can't be read or moved out of the settings file; <see cref="SecretOutcome.Ok"/> when all is well.</summary>
    public SecretOutcome Problem => _problems.Values.FirstOrDefault();

    /// <summary>What is wrong, for the settings page; "" when nothing is.</summary>
    public string Notice
    {
        get
        {
            if (NeedsBackupChoice)
                return $"The settings file was damaged, so OrbitOS uses its backup. That still holds {Labels(_backupChoice)}, maybe not the latest. "
                    + "Use them, or forget them and enter them again? Until you choose, no setting can be saved."
                    + (Problem is SecretOutcome.Ok or SecretOutcome.Failed ? "" : " " + Explain(Problem));
            if (Problem == SecretOutcome.Ok) return "";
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
        var done = await Task.Run(vault.ResetDamagedFile) == SecretOutcome.Ok;
        await LoadAsync();
        return done;
    }

    /// <summary>The player's answer to <see cref="NeedsBackupChoice"/>.</summary>
    /// <param name="use">Use the keys in the backup, unless the store has others. False: forget them.</param>
    public async Task ResolveBackupAsync(bool use)
    {
        if (!NeedsBackupChoice) return;
        // From the disk again: the live settings no longer hold what the choice is about.
        await FetchAsync(file.Load, use ? BackupSecretRecovery.RestoreWhenAbsent : BackupSecretRecovery.DiscardWhenAbsent, mayPrompt: true);
        // Nothing could be saved until now, so what changed since the start is only in memory.
        if (!NeedsBackupChoice) file.Save(live);
    }

    /// <summary>
    /// Stores the secrets <paramref name="draft"/> changes and removes the ones it empties. Only for something the
    /// player just asked for: the desktop may ask them to unlock the keyring. Anything but <see cref="SecretOutcome.Ok"/>:
    /// one was not stored. Those before it are, and calling again does the rest.
    /// </summary>
    /// <param name="draft">The settings wanted.</param>
    /// <param name="allowUnencrypted">The player agreed to a plain file, after <see cref="SecretOutcome.WouldBeUnencrypted"/>.</param>
    public async Task<SecretOutcome> TryStoreAsync(SettingsDraft draft, bool allowUnencrypted)
    {
        var changed = Slots.Where(s => s.Wanted(draft) != _stored.GetValueOrDefault(s.Name)).ToArray();
        foreach (var slot in changed)
        {
            var wanted = slot.Wanted(draft);
            var outcome = await Task.Run(() => wanted is null ? vault.TryDelete(slot.Name, mayPrompt: true)
                : vault.TryWrite(slot.Name, wanted, mayPrompt: true, allowUnencrypted));
            if (outcome != SecretOutcome.Ok) return outcome;
            Settle(slot, wanted);
        }
        if (changed.Length > 0) await DescribeAsync();
        return SecretOutcome.Ok;
    }

    /// <summary>Call after the settings file was written: removes what <see cref="TryStoreAsync"/> replaced from the old copies beside it.</summary>
    public void CleanUpOldCopies()
    {
        if (!_cleanUp) return;
        _cleanUp = file.ScrubStaleCopies([.. InFile.Select(s => s.JsonPath)]) != StaleCopyCleanup.Clean;
    }

    private Task LoadAsync(bool mayPrompt) => NeedsBackupChoice && !mayPrompt ? Task.CompletedTask
        : FetchAsync(Copy, BackupSecretRecovery.RequireDecision, mayPrompt);

    private OrbitOSSettings Copy() => JsonSerializer.Deserialize<OrbitOSSettings>(JsonSerializer.SerializeToUtf8Bytes(live))!;

    /// <param name="source">The settings to move the secrets out of; called on the UI thread.</param>
    private async Task FetchAsync(Func<OrbitOSSettings> source, BackupSecretRecovery recovery, bool mayPrompt)
    {
        var from = source();
        var (migration, read) = await Task.Run(() =>
        {
            // Unlock first, on its own: the migration holds up every save while it runs. One refusal is enough.
            foreach (var slot in mayPrompt ? Slots : [])
                if (vault.Read(slot.Name, mayPrompt: true).Status == SecretReadStatus.Unavailable) break;
            var moved = file.MigrateSecrets(from, vault, InFile, backupRecovery: recovery);
            return (moved, Slots.ToDictionary(s => s.Name, s => vault.Read(s.Name)));
        });

        _backupChoice = [.. migration.RecoveryRequired];
        var rewrite = false;
        foreach (var slot in Slots)
        {
            var inFile = slot.InFile.Get(live);
            if (NeedsBackupChoice || inFile is null || migration.Pending.GetValueOrDefault(slot.Name) is SecretOutcome.Ok)
            {
                rewrite |= inFile is not null;
                var found = read[slot.Name];
                if (found.Status == SecretReadStatus.Unavailable) Fail(slot, found.Outcome);
                else Settle(slot, found.Value, apply: true);
            }
            else
            {
                // The store did not take it, so the file keeps it and it is used from there.
                slot.Set(live, inFile);
                slot.SetUnreadable(live, false);
                _stored[slot.Name] = inFile;
                _problems[slot.Name] = migration.Pending[slot.Name];
            }
        }
        if (NeedsBackupChoice)
            Failures.Prompt(BackupArea, "The settings file was damaged and its backup holds older keys. Open Settings to say whether to use them. Until then no setting can be saved.");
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
        if (apply) slot.Set(live, value);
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
