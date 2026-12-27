using System.Text.RegularExpressions;

namespace OrbitOS.App.Services.Replay;

/// <summary>A program that keeps the last moments of gameplay and saves them on a shortcut.</summary>
/// <remarks>Neither one documents how another app can read or change its state. Anything unexpected reads as "not on".</remarks>
public abstract class ReplayRecorder(IReplayPc pc)
{
    /// <summary>The PC it runs on.</summary>
    protected IReplayPc Pc { get; } = pc;

    /// <summary>Its name, for the player.</summary>
    public abstract string Name { get; }

    /// <summary>Whether its instant replay is on.</summary>
    public abstract bool IsOn { get; }

    /// <summary>The shortcut that saves the replay, as virtual-key codes.</summary>
    public abstract IReadOnlyList<int> SaveKeys { get; }

    /// <summary>Where it saves clips, possibly in a folder per game.</summary>
    protected abstract string? ClipFolder { get; }

    /// <summary>What to tell the player when it saved nothing.</summary>
    public abstract string NotSaved { get; }

    /// <summary>Whether a clip has been written since <paramref name="since"/>.</summary>
    public bool HasClipSince(DateTimeOffset since)
        => ClipFolder is { } folder && Directory.Exists(folder)
           && new DirectoryInfo(folder)
               .EnumerateFiles("*.mp4", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 1 })
               .Any(f => f.LastWriteTimeUtc >= since.UtcDateTime);
}

/// <summary>The Xbox Game Bar's "Record what happened".</summary>
public sealed class GameBarRecorder(IReplayPc pc) : ReplayRecorder(pc)
{
    internal const string GameDvr = @"Software\Microsoft\Windows\CurrentVersion\GameDVR";
    internal const string GameConfig = @"System\GameConfigStore";

    /// <summary>Everything that has to be on. The first two are Windows' capture switch, the last is the replay's own.</summary>
    private static readonly (string Key, string Name)[] Switches =
        [(GameConfig, "GameDVR_Enabled"), (GameDvr, "AppCaptureEnabled"), (GameDvr, "HistoricalCaptureEnabled")];

    /// <inheritdoc />
    public override string Name => "Xbox Game Bar";

    /// <inheritdoc />
    public override bool IsOn => Switches.All(s => Pc.ReadNumber(s.Key, s.Name) == 1);

    /// <summary>Win+Alt+G. Windows keeps it even when the player adds a shortcut of their own.</summary>
    public override IReadOnlyList<int> SaveKeys { get; } = [0x5B, 0x12, 0x47];

    /// <inheritdoc />
    protected override string? ClipFolder => Pc.CapturesFolder;

    /// <inheritdoc />
    public override string NotSaved => Resources.StarCitizenStrings.ReplayNotSavedXbox;

    /// <summary>Turns it on in Windows' settings.</summary>
    public void TurnOn()
    {
        foreach (var (key, name) in Switches)
            if (Pc.ReadNumber(key, name) != 1) Pc.WriteNumber(key, name, 1);
    }
}

/// <summary>Instant Replay in the NVIDIA App's overlay (ShadowPlay), or in GeForce Experience before it.</summary>
public sealed partial class NvidiaRecorder(IReplayPc pc) : ReplayRecorder(pc)
{
    internal const string ShadowPlay = @"Software\NVIDIA Corporation\Global\ShadowPlay\NVSPCAPS";
    internal const string ReplayFlag = "{1B1D3DAA-601D-49E5-8508-81736CA28C6D}";
    internal const string OverlaySettings = @"NVIDIA Corporation\NVIDIA Overlay\ShareSettings.json";

    /// <summary>The overlay's process: the NVIDIA App's, then GeForce Experience's.</summary>
    private static readonly string[] OverlayProcesses = ["NVIDIA Overlay", "NVIDIA Share"];

    private const int LongestShortcut = 4;

    /// <inheritdoc />
    public override string Name => "NVIDIA";

    /// <summary>The overlay is on and running, so its shortcuts work.</summary>
    public bool IsAvailable => Pc.ReadNumber(ShadowPlay, "IsShadowPlayEnabled") == 1 && OverlayProcesses.Any(Pc.IsRunning);

    /// <inheritdoc />
    public override bool IsOn => IsAvailable && State == true;

    /// <summary>
    /// Known to be off. Turning it on is a toggle, so not knowing must never count as off: that would turn it off.
    /// </summary>
    public bool IsOff => IsAvailable && State == false;

    /// <summary>On or off, or null when the registry has no answer or the overlay's own file disagrees with it.</summary>
    private bool? State
    {
        get
        {
            bool? flag = Pc.ReadNumber(ShadowPlay, ReplayFlag) switch { 1 => true, 0 => false, _ => null };
            if (Pc.ReadLocalAppData(OverlaySettings) is { } json && IrEnabled().Match(json) is { Success: true } m
                && m.Groups[1].Value == "true" != flag)
                return null;
            return flag;
        }
    }

    /// <summary>The player's own shortcut, Alt+F10 unless they changed it. Empty: none set.</summary>
    public override IReadOnlyList<int> SaveKeys => Shortcut("DVRHKey");

    /// <summary>The shortcut that turns it on or off, Alt+Shift+F10 unless changed. Empty: none set.</summary>
    public IReadOnlyList<int> ToggleKeys => Shortcut("IRToggleHKey");

    /// <inheritdoc />
    protected override string? ClipFolder => Pc.ReadText(ShadowPlay, "DefaultPathW");

    /// <inheritdoc />
    public override string NotSaved => Resources.StarCitizenStrings.ReplayNotSavedNvidia;

    private IReadOnlyList<int> Shortcut(string name)
    {
        if (Pc.ReadNumber(ShadowPlay, name + "Count") is not { } count || count is < 1 or > LongestShortcut) return [];
        var keys = new int[count];
        for (var i = 0; i < keys.Length; i++)
        {
            if (Pc.ReadNumber(ShadowPlay, name + i) is not { } key || key is < 1 or > 254) return [];
            keys[i] = key;
        }
        return keys;
    }

    [GeneratedRegex("\"irEnabled\"\\s*:\\s*(true|false)")]
    private static partial Regex IrEnabled();
}
