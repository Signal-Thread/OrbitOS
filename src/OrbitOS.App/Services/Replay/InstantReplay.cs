namespace OrbitOS.App.Services.Replay;

/// <summary>What came of pressing a shortcut.</summary>
public enum ReplayRequest
{
    /// <summary>The shortcut was pressed.</summary>
    Sent,
    /// <summary>Star Citizen is not the window in front, so something else would have been saved.</summary>
    GameNotInFront,
    /// <summary>A key such as Shift is held, which would make it a different shortcut. Try again shortly.</summary>
    KeysHeld,
    /// <summary>Windows refused the key press, or no shortcut is set.</summary>
    Blocked,
}

/// <summary>
/// The instant replay on this PC: NVIDIA's when it is on, else the Xbox Game Bar's. It never turns one on by itself.
/// </summary>
public sealed class InstantReplay(IReplayPc? pc)
{
    private static readonly int[] Modifiers = [0x10, 0x11, 0x12, 0x5B, 0x5C]; // Shift, Ctrl, Alt, Win, right Win

    private readonly NvidiaRecorder? _nvidia = pc is null ? null : new(pc);
    private readonly GameBarRecorder? _gameBar = pc is null ? null : new(pc);

    /// <summary>The real PC on Windows, nothing elsewhere.</summary>
    public static InstantReplay CreateForPlatform(IReadOnlyList<string> gameProcessNames)
        => new(OperatingSystem.IsWindows() ? new WindowsReplayPc(gameProcessNames) : null);

    /// <summary>Whether this kind of PC has an instant replay at all.</summary>
    public bool IsSupported => pc is not null;

    /// <summary>The recorder that is on, or null.</summary>
    public ReplayRecorder? Active => _nvidia is { IsOn: true } ? _nvidia : _gameBar is { IsOn: true } ? _gameBar : null;

    /// <summary>NVIDIA's, while it is off and OrbitOS can turn it on.</summary>
    public NvidiaRecorder? NvidiaToTurnOn => _nvidia is { IsOff: true, ToggleKeys.Count: > 0 } ? _nvidia : null;

    /// <summary>The Xbox Game Bar's.</summary>
    public GameBarRecorder? GameBar => _gameBar;

    /// <summary>
    /// Presses a recorder's shortcut. Keys of it that the player already holds are left
    /// alone: letting go of them would change what the player is doing.
    /// </summary>
    /// <param name="shortcut">The keys, the one that fires it last.</param>
    /// <param name="onlyInGame">Refuse unless the game is in front.</param>
    public ReplayRequest Press(IReadOnlyList<int> shortcut, bool onlyInGame = true)
    {
        if (pc is null || shortcut.Count == 0) return ReplayRequest.Blocked;
        if (onlyInGame && !pc.IsGameInFront()) return ReplayRequest.GameNotInFront;
        if (Modifiers.Except(shortcut).Any(pc.IsDown)) return ReplayRequest.KeysHeld;
        // The last key is what fires the shortcut, so it always has to be pressed anew.
        if (pc.IsDown(shortcut[^1])) return ReplayRequest.KeysHeld;
        return pc.Press(shortcut.Where(k => !pc.IsDown(k)).ToArray()) ? ReplayRequest.Sent : ReplayRequest.Blocked;
    }
}
