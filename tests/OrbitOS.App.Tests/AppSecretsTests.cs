using Nexus.Core.Secrets;
using Nexus.Core.Telemetry;
using Nexus.UI.Telemetry;
using OrbitOS.App.Settings;

namespace OrbitOS.App.Tests;

/// <summary>The passphrase and the UEX keys live in the credential store: moving there, changing, removing, and a store that is away.</summary>
public sealed class AppSecretsTests : IDisposable, ISettingsEffects
{
    // Made up. Distinct enough to find in any file.
    private const string Phrase = "test-passphrase-1", Token = "test-token-2", Key = "test-key-3";
    private const string OldFile = $$$"""{"TelemetryPassphrase":"{{{Phrase}}}","SpeakAlerts":false,"UexTradeLog":{"Enabled":true,"TestMode":false,"AppToken":"{{{Token}}}","SecretKey":"{{{Key}}}"}}""";

    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("orbitos-secrets-");
    private readonly FakeSecretStore _vault = new();
    private OrbitOSSettingsStore _file;
    private OrbitOSSettings _live = null!;
    private AppSecrets _secrets = null!;

    public AppSecretsTests() => _file = new(SettingsPath);

    public void Dispose()
    {
        _dir.Delete(recursive: true);
        UserPrompts.Clear("Settings: save");
        UserPrompts.Clear("Settings: keys in the backup");
    }

    private string SettingsPath => Path.Combine(_dir.FullName, "settings.json");

    private async Task Start()
    {
        _file = new(SettingsPath);
        _live = _file.Load();
        _secrets = new(_live, _file, _vault);
        await _secrets.LoadAsync();
    }

    private async Task<SettingsApplied> Save(Func<SettingsDraft, SettingsDraft> edit, bool allowUnencrypted = false)
    {
        var coordinator = new SettingsCoordinator(_live, _file.TrySave, this, new UsageStats(() => false));
        var result = await coordinator.TryApplyAsync(edit(SettingsDraft.From(_live)), false, d => _secrets.TryStoreAsync(d, allowUnencrypted));
        if (result.Saved) _secrets.CleanUpOldCopies();
        return result;
    }

    private (string?, string?, string?) InUse => (_live.TelemetryPassphrase, _live.UexTradeLog.AppToken, _live.UexTradeLog.SecretKey);

    private void AssertNoFileHoldsASecret() => Assert.All(_dir.GetFiles(), f =>
    {
        var text = File.ReadAllText(f.FullName);
        Assert.All(new[] { Phrase, Token, Key }, secret => Assert.DoesNotContain(secret, text, StringComparison.Ordinal));
    });

    [Fact]
    public async Task Keys_in_an_older_settings_file_move_to_the_store_and_out_of_every_copy()
    {
        File.WriteAllText(SettingsPath, OldFile);
        File.WriteAllText(SettingsPath + ".bak", OldFile);
        await Start();

        Assert.Equal((Phrase, Token, Key), InUse);
        Assert.Equal([Key, Phrase, Token], _vault.Values.Values.Order());
        AssertNoFileHoldsASecret();
        Assert.Equal("", _secrets.Notice);

        await Start();
        Assert.Equal((Phrase, Token, Key), InUse);
        Assert.False(_live.SpeakAlerts);
        Assert.True(_live.UexTradeLog is { Enabled: true, TestMode: false, HasKeys: true });
    }

    [Fact]
    public async Task Saving_other_settings_neither_asks_the_store_nor_writes_a_secret_to_the_file()
    {
        File.WriteAllText(SettingsPath, OldFile);
        await Start();
        _vault.Calls.Clear();
        _vault.State = SecretOutcome.Locked;

        Assert.True((await Save(d => d with { ShieldAdvice = true })).Saved);
        _file.Save(_live);

        Assert.Empty(_vault.Calls);
        AssertNoFileHoldsASecret();
        Assert.Equal((Phrase, Token, Key), InUse);
    }

    [Fact]
    public async Task A_locked_keyring_keeps_the_old_file_in_use_until_the_player_unlocks_it()
    {
        File.WriteAllText(SettingsPath, OldFile);
        _vault.State = SecretOutcome.Locked;
        await Start();
        Assert.Equal((Phrase, Token, Key), InUse);
        Assert.Contains("locked", _secrets.Notice);
        Assert.Contains("stay readable in the settings file", _secrets.Notice);

        // Other settings can be saved, and lose nothing.
        Assert.True((await Save(d => d with { ShieldAdvice = true })).Saved);
        await Start();
        Assert.Equal((Phrase, Token, Key), InUse);

        _vault.UnlocksWhenAsked = true;
        await _secrets.UnlockAsync();
        Assert.Equal("", _secrets.Notice);
        Assert.Equal((Phrase, Token, Key), InUse);
        AssertNoFileHoldsASecret();
        Assert.True(_file.Peek().ShieldAdvice);
    }

    [Fact]
    public async Task A_locked_keyring_is_never_shown_as_no_keys_and_an_untouched_page_deletes_nothing()
    {
        _vault.Values["uex-app-token"] = Token;
        _vault.Values["uex-secret-key"] = Key;
        _vault.State = SecretOutcome.Locked;
        await Start();
        Assert.False(_live.UexTradeLog.HasKeys);
        Assert.True(_live.UexTradeLog.KeysUnreadable && _live.PassphraseUnreadable);
        Assert.Contains("can't tell whether you saved the telemetry passphrase, the UEX app token and the UEX secret key", _secrets.Notice);

        _vault.UnlocksWhenAsked = true;
        Assert.True((await Save(d => d with { ShieldAdvice = true })).Saved);
        await _secrets.UnlockAsync();

        Assert.Equal((null, Token, Key), InUse);
        Assert.False(_live.UexTradeLog.KeysUnreadable || _live.PassphraseUnreadable);
    }

    [Fact]
    public async Task A_removed_key_is_gone_at_once_and_a_removal_that_failed_is_tried_again()
    {
        File.WriteAllText(SettingsPath, OldFile);
        await Start();
        _vault.State = SecretOutcome.Locked;

        var result = await Save(d => d with { UexAppToken = "", ShieldAdvice = true });
        Assert.Equal(new SettingsApplied(false, SecretOutcome.Locked), result);
        Assert.Null(_live.UexTradeLog.AppToken);
        Assert.False(_live.ShieldAdvice);
        Assert.Contains("uex-app-token", _vault.Values.Keys);

        _vault.State = SecretOutcome.Ok;
        Assert.True((await Save(d => d)).Saved);
        Assert.DoesNotContain("uex-app-token", _vault.Values.Keys);
        await Start();
        Assert.Equal((Phrase, null, Key), InUse);
    }

    [Fact]
    public async Task A_key_that_never_left_the_old_file_is_removed_from_every_copy_too()
    {
        File.WriteAllText(SettingsPath, OldFile);
        _vault.FailingWrites["uex-app-token"] = SecretOutcome.Failed;
        await Start();
        Assert.Contains(Token, File.ReadAllText(SettingsPath));

        Assert.True((await Save(d => d with { UexAppToken = null })).Saved);
        AssertNoFileHoldsASecret();
    }

    [Fact]
    public async Task One_key_that_can_not_be_stored_keeps_the_new_settings_out_of_the_file()
    {
        await Start();
        _vault.FailingWrites["uex-secret-key"] = SecretOutcome.Failed;
        SettingsDraft Wanted(SettingsDraft d) => d with { UexEnabled = true, UexAppToken = Token, UexSecretKey = Key };

        Assert.Equal(new SettingsApplied(false, SecretOutcome.Failed), await Save(Wanted));
        Assert.False(_live.UexTradeLog.Enabled);
        Assert.Equal((null, Token, null), InUse);   // stored, so in use after the next start too

        // Saving something else, from a page that was opened again, keeps it.
        Assert.True((await Save(d => d with { ShieldAdvice = true })).Saved);
        Assert.Equal(Token, _vault.Values["uex-app-token"]);

        _vault.FailingWrites.Clear();
        _vault.Calls.Clear();
        Assert.True((await Save(Wanted)).Saved);
        Assert.Equal(["write uex-secret-key"], _vault.Calls);
        Assert.Equal((null, Token, Key), InUse);
        AssertNoFileHoldsASecret();
    }

    [Fact]
    public async Task Keys_go_to_an_unencrypted_file_only_when_the_player_agrees()
    {
        await Start();
        _vault.FailingWrites["uex-app-token"] = SecretOutcome.WouldBeUnencrypted;

        Assert.Equal(new SettingsApplied(false, SecretOutcome.WouldBeUnencrypted), await Save(d => d with { UexAppToken = Token }));
        Assert.Empty(_vault.Values);
        Assert.True((await Save(d => d with { UexAppToken = Token }, allowUnencrypted: true)).Saved);
        Assert.Equal(Token, _vault.Values["uex-app-token"]);
    }

    [Fact]
    public async Task What_the_player_takes_back_stops_before_the_keyring_is_asked()
    {
        File.WriteAllText(SettingsPath, OldFile);
        await Start();
        var answer = new TaskCompletionSource<SecretOutcome>();
        var coordinator = new SettingsCoordinator(_live, _file.TrySave, this, new UsageStats(() => false));
        var save = coordinator.TryApplyAsync(SettingsDraft.From(_live) with { UexEnabled = false, UexAppToken = "other", ShieldAdvice = true }, false, _ => answer.Task);

        Assert.False(_live.UexTradeLog.Enabled);
        Assert.Equal(1, _optedOut);
        Assert.False(_live.ShieldAdvice);

        answer.SetResult(SecretOutcome.Locked);
        Assert.False((await save).Saved);
        Assert.False(_live.UexTradeLog.Enabled);
        Assert.False(_live.ShieldAdvice);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Keys_from_a_backup_are_used_only_when_the_player_says_so(bool use)
    {
        File.WriteAllText(SettingsPath, "{ damaged");
        File.WriteAllText(SettingsPath + ".bak", OldFile);
        await Start();
        Assert.True(_secrets.NeedsBackupChoice);
        Assert.Equal((null, null, null), InUse);
        Assert.Contains(UserPrompts.Current, p => p.Key == "Settings: keys in the backup");
        // Turned off while nothing could be saved.
        _live.UseCommunityData = false;
        _live.ShieldAdvice = true;

        await _secrets.ResolveBackupAsync(use);

        Assert.False(_secrets.NeedsBackupChoice);
        Assert.DoesNotContain(UserPrompts.Current, p => p.Key == "Settings: keys in the backup");
        Assert.Equal(use ? (Phrase, Token, Key) : (null, null, null), InUse);
        var saved = File.ReadAllText(SettingsPath);
        Assert.Contains("\"ShieldAdvice\": true", saved);
        Assert.DoesNotContain(Token, saved);
        Assert.DoesNotContain(Token, File.ReadAllText(SettingsPath + ".bak"));
    }

    /// <summary>Holds the store in a call that asks the player, until the result is disposed.</summary>
    private sealed class Prompt : IDisposable
    {
        private readonly ManualResetEventSlim _answered = new();
        private readonly TaskCompletionSource _asked = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Prompt(FakeSecretStore vault) => vault.WhileAsking = () => { _asked.TrySetResult(); _answered.Wait(TimeSpan.FromSeconds(30)); };

        public Task Asked => _asked.Task;

        public void Dispose() => _answered.Set();
    }

    [Fact]
    public async Task A_save_while_the_backup_is_being_restored_does_not_destroy_the_keys_in_it()
    {
        File.WriteAllText(SettingsPath, "{ damaged");
        File.WriteAllText(SettingsPath + ".bak", OldFile);
        await Start();

        using var prompt = new Prompt(_vault);
        var restore = _secrets.ResolveBackupAsync(use: true);
        await prompt.Asked;
        Assert.False(_file.TrySave(_live));
        prompt.Dispose();
        await restore;

        Assert.Equal((Phrase, Token, Key), InUse);
        Assert.Equal(3, _vault.Values.Count);
    }

    [Theory]
    [InlineData(true, Token)]
    [InlineData(false, "newer-token")]
    public async Task An_older_settings_file_put_back_replaces_a_stored_key_only_when_the_player_says_so(bool useFile, string kept)
    {
        _vault.Values["uex-app-token"] = "newer-token";
        File.WriteAllText(SettingsPath, OldFile);
        await Start();

        Assert.True(_secrets.FileDiffersFromStore);
        Assert.Contains("the UEX app token, but others are stored", _secrets.Notice);
        Assert.Equal("newer-token", _live.UexTradeLog.AppToken);
        Assert.Equal("newer-token", _vault.Values["uex-app-token"]);

        await _secrets.ResolveBackupAsync(useFile);

        Assert.Equal("", _secrets.Notice);
        Assert.Equal((Phrase, kept, Key), InUse);
        Assert.Equal(kept, _vault.Values["uex-app-token"]);
        AssertNoFileHoldsASecret();
    }

    private async Task StartWithAConflict()
    {
        _vault.Values["uex-app-token"] = "newer-token";
        File.WriteAllText(SettingsPath, OldFile);
        await Start();
        Assert.True(_secrets.FileDiffersFromStore);
    }

    [Theory]
    [InlineData(true, SecretOutcome.Locked)]
    [InlineData(false, SecretOutcome.Locked)]
    [InlineData(true, SecretOutcome.Failed)]
    public async Task A_choice_the_store_could_not_carry_out_is_asked_again(bool useFile, SecretOutcome why)
    {
        await StartWithAConflict();
        if (why == SecretOutcome.Locked) _vault.State = why;
        else _vault.FailingWrites["uex-app-token"] = why;

        await _secrets.ResolveBackupAsync(useFile);

        Assert.True(_secrets.FileDiffersFromStore);
        Assert.False(_file.TrySave(_live));
        Assert.Contains(Token, File.ReadAllText(SettingsPath));
    }

    [Fact]
    public async Task Another_key_the_store_did_not_take_stays_in_the_file_when_the_choice_is_made()
    {
        _vault.FailingWrites["uex-secret-key"] = SecretOutcome.Failed;
        await StartWithAConflict();

        await _secrets.ResolveBackupAsync(use: false);

        Assert.Equal((Phrase, "newer-token", Key), InUse);
        Assert.Contains("the UEX secret key stay readable in the settings file", _secrets.Notice);
        Assert.Contains(Key, File.ReadAllText(SettingsPath));
        Assert.DoesNotContain(Token, File.ReadAllText(SettingsPath));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Keys_removed_before_the_choice_do_not_come_back_with_it(bool useFile)
    {
        await StartWithAConflict();
        Assert.False((await Save(d => d with { TelemetryPassphrase = null, UexAppToken = null })).Saved);

        await _secrets.ResolveBackupAsync(useFile);

        Assert.Equal((null, null, Key), InUse);
        Assert.Equal([Key], _vault.Values.Values);
        AssertNoFileHoldsASecret();
    }

    [Fact]
    public async Task A_save_waiting_behind_the_choice_does_not_undo_it()
    {
        await StartWithAConflict();
        using var prompt = new Prompt(_vault);
        var choice = _secrets.ResolveBackupAsync(use: true);
        await prompt.Asked;
        var save = Save(d => d with { UexSecretKey = "typed" });
        prompt.Dispose();
        await choice;

        Assert.True((await save).Saved);
        Assert.Equal((Phrase, Token, "typed"), InUse);
        Assert.Equal(Token, _vault.Values["uex-app-token"]);
    }

    [Fact]
    public async Task A_key_removed_from_the_old_file_stays_out_of_use_when_unlocking_fails()
    {
        File.WriteAllText(SettingsPath, OldFile);
        _vault.State = SecretOutcome.Locked;
        await Start();
        Assert.False((await Save(d => d with { UexAppToken = null })).Saved);

        await _secrets.UnlockAsync();

        Assert.Equal((Phrase, null, Key), InUse);
    }

    [Fact]
    public async Task Saving_while_the_keyring_is_being_unlocked_does_not_delete_the_keys_the_page_could_not_show()
    {
        _vault.Values["uex-app-token"] = Token;
        _vault.State = SecretOutcome.Locked;
        await Start();
        _vault.UnlocksWhenAsked = true;

        using var prompt = new Prompt(_vault);
        var unlock = _secrets.UnlockAsync();
        await prompt.Asked;
        var save = Save(d => d with { UexSecretKey = Key, ShieldAdvice = true });
        prompt.Dispose();
        await unlock;

        Assert.True((await save).Saved);
        Assert.Equal((null, Token, Key), InUse);
        Assert.Equal(Token, _vault.Values["uex-app-token"]);
    }

    [Fact]
    public async Task An_unreadable_key_is_removed_when_the_player_emptied_its_box_and_only_then()
    {
        _vault.Values["uex-app-token"] = Token;
        _vault.Values["uex-secret-key"] = Key;
        _vault.State = SecretOutcome.Locked;
        await Start();

        var emptied = new SecretEdits(false, UexAppToken: true, false);
        Assert.Equal(SecretOutcome.Locked, await _secrets.TryStoreAsync(SettingsDraft.From(_live), false, emptied));
        _vault.UnlocksWhenAsked = true;
        Assert.Equal(SecretOutcome.Ok, await _secrets.TryStoreAsync(SettingsDraft.From(_live), false, emptied));

        Assert.Equal([Key], _vault.Values.Values);
    }

    [Fact]
    public async Task A_key_the_player_removed_does_not_come_back_when_the_store_is_read_again()
    {
        File.WriteAllText(SettingsPath, OldFile);
        await Start();
        _vault.State = SecretOutcome.Locked;
        Assert.False((await Save(d => d with { UexAppToken = null })).Saved);

        _vault.State = SecretOutcome.Ok;
        await _secrets.UnlockAsync();
        Assert.Equal((Phrase, null, Key), InUse);

        // The same key again is an answer too.
        Assert.True((await Save(d => d with { UexAppToken = Token })).Saved);
        await _secrets.UnlockAsync();
        Assert.Equal((Phrase, Token, Key), InUse);
    }

    [Fact]
    public async Task A_damaged_copy_that_may_hold_keys_is_shown_until_the_player_deletes_it()
    {
        File.WriteAllText(SettingsPath, OldFile.TrimEnd('}'));
        await Start();
        Assert.True(_secrets.OldCopyMayHoldKeys);
        Assert.Contains("readable text", _secrets.Notice);

        await _secrets.DeleteOldCopiesAsync();

        Assert.Equal("", _secrets.Notice);
        AssertNoFileHoldsASecret();
    }

    [Fact]
    public async Task A_damaged_copy_goes_once_the_player_entered_or_removed_every_key()
    {
        File.WriteAllText(SettingsPath, OldFile.TrimEnd('}'));
        await Start();

        await Save(d => d with { TelemetryPassphrase = "new-phrase", UexAppToken = "new-token" });
        Assert.True(_secrets.OldCopyMayHoldKeys);
        await Save(d => d with { UexAppToken = null });   // given up, so the old one is of no use either
        await Save(d => d with { UexSecretKey = "new-key" });

        Assert.False(_secrets.OldCopyMayHoldKeys);
        AssertNoFileHoldsASecret();
    }

    [Fact]
    public async Task The_passphrase_imported_from_EDNexus_goes_to_the_store()
    {
        var ednexus = Path.Combine(_dir.FullName, "ednexus.json");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Fixtures", "ednexus-settings-with-star-citizen.json"), ednexus);
        _live = _file.LoadOrImport([new EdNexusSettingsImporter([ednexus])]);
        await Start();

        Assert.Equal("hunter2-passphrase", _live.TelemetryPassphrase);
        Assert.Equal("hunter2-passphrase", _vault.Values["telemetry-passphrase"]);
        Assert.DoesNotContain("hunter2", File.ReadAllText(SettingsPath));
    }

    [Fact]
    public void The_uninstaller_knows_every_key()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root!.FullName, "OrbitOS.slnx"))) root = root.Parent;
        var script = File.ReadAllText(Path.Combine(root.FullName, "installer", "windows", "orbitos.iss"));
        Assert.Contains($"/delete:{OrbitOSApp.Identity.Name}/", script);
        Assert.All(AppSecrets.Names, name => Assert.Contains($"DeleteCredential('{name}')", script));
    }

    private int _optedOut;
    void ISettingsEffects.ReportingChanged() { }
    void ISettingsEffects.GameSourceChanged() { }
    void ISettingsEffects.DiscordChanged() { }
    void ISettingsEffects.VoiceChanged() { }
    void ISettingsEffects.OverlayChanged() { }
    void ISettingsEffects.ReplaysTurnedOff() { }
    void ISettingsEffects.KeybindBackupChanged() { }
    void ISettingsEffects.OptedOut() => _optedOut++;
}
