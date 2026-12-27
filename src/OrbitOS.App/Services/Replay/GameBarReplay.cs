using System.Diagnostics;
using System.Runtime.InteropServices;

namespace OrbitOS.App.Services.Replay;

/// <summary>
/// Saves the Xbox Game Bar's instant replay by pressing its shortcut, Win+Alt+G ("Record last 30 seconds").
/// </summary>
/// <remarks>
/// Windows has no API for this that another app may use: <c>AppRecordingManager</c> records only the calling app, and
/// <c>AppCaptureServices</c> needs a capability Microsoft grants per app. The shortcut is addressed to Windows and is
/// pressed only while the game is in front, because the Game Bar records whichever window is.
/// </remarks>
public sealed class GameBarReplay : IInstantReplay
{
    private const ushort VkShift = 0x10, VkControl = 0x11, VkAlt = 0x12, VkG = 0x47, VkLeftWin = 0x5B, VkRightWin = 0x5C;

    private readonly IReadOnlyList<string> _gameProcessNames;

    /// <param name="gameProcessNames">The game client's process names, without <c>.exe</c>.</param>
    public GameBarReplay(IReadOnlyList<string> gameProcessNames)
        => _gameProcessNames = gameProcessNames ?? throw new ArgumentNullException(nameof(gameProcessNames));

    /// <inheritdoc />
    public bool IsSupported => RuntimeInformation.IsOSPlatform(OSPlatform.Windows);

    /// <inheritdoc />
    public ReplayRequest Request()
    {
        if (!GameIsInFront()) return ReplayRequest.GameNotInFront;
        if (IsDown(VkShift) || IsDown(VkControl)) return ReplayRequest.KeysHeld;

        var keys = Chord(altHeld: IsDown(VkAlt), winHeld: IsDown(VkLeftWin) || IsDown(VkRightWin));
        var inputs = keys.Select(k => new Input { Type = 1, Keyboard = new KeyboardInput { VirtualKey = k.Key, Flags = k.Up ? 2u : 0u } }).ToArray();
        return SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>()) == inputs.Length ? ReplayRequest.Sent : ReplayRequest.Blocked;
    }

    /// <summary>
    /// The key events for Win+Alt+G. A modifier the player already holds is left alone: releasing it for them would
    /// change what they are doing.
    /// </summary>
    internal static IReadOnlyList<(ushort Key, bool Up)> Chord(bool altHeld, bool winHeld)
    {
        var modifiers = new List<ushort>();
        if (!winHeld) modifiers.Add(VkLeftWin);
        if (!altHeld) modifiers.Add(VkAlt);
        return
        [
            .. modifiers.Select(m => (m, false)),
            (VkG, false), (VkG, true),
            .. Enumerable.Reverse(modifiers).Select(m => (m, true)),
        ];
    }

    /// <inheritdoc />
    public bool HasClipSince(DateTimeOffset since) => HasClipSince(CapturesFolder(), since);

    internal static bool HasClipSince(string folder, DateTimeOffset since)
        => Directory.Exists(folder)
           && new DirectoryInfo(folder).EnumerateFiles("*.mp4").Any(f => f.LastWriteTimeUtc >= since.UtcDateTime);

    /// <summary>Where the Game Bar saves clips: the "Captures" known folder, which the player can move.</summary>
    private static string CapturesFolder()
    {
        var path = IntPtr.Zero;
        try
        {
            if (SHGetKnownFolderPath(AppCaptures, 0, IntPtr.Zero, out path) == 0 && Marshal.PtrToStringUni(path) is { Length: > 0 } folder)
                return folder;
        }
        finally
        {
            Marshal.FreeCoTaskMem(path);
        }
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "Captures");
    }

    private bool GameIsInFront()
    {
        var window = GetForegroundWindow();
        if (window == IntPtr.Zero || GetWindowThreadProcessId(window, out var pid) == 0) return false;
        try
        {
            using var process = Process.GetProcessById((int)pid);
            return _gameProcessNames.Contains(process.ProcessName, StringComparer.OrdinalIgnoreCase);
        }
        catch (ArgumentException)
        {
            return false; // it closed in between, so it is not in front
        }
    }

    private static bool IsDown(ushort key) => GetAsyncKeyState(key) < 0;

    private static readonly Guid AppCaptures = new("EDC0FE71-98D8-4F4A-B920-C8DC133CB165");

    /// <summary>
    /// Win32 <c>INPUT</c> for a key event. The union starts on a pointer boundary and is as large as its mouse member,
    /// 8 bytes more than the keyboard one; SendInput refuses any other size.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct Input
    {
        public uint Type;
        public KeyboardInput Keyboard;
        private readonly uint _mouseMemberTail1, _mouseMemberTail2;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct KeyboardInput
    {
        public ushort VirtualKey;
        public ushort ScanCode;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, Input[] inputs, int size);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out IntPtr path);
}
