using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Win32;

namespace OrbitOS.App.Services.Replay;

/// <summary>The real PC.</summary>
/// <param name="gameProcessNames">The game client's process names, without <c>.exe</c>.</param>
[SupportedOSPlatform("windows")]
public sealed class WindowsReplayPc(IReadOnlyList<string> gameProcessNames) : IReplayPc
{
    /// <summary>NVIDIA's overlay misses a shortcut that is let go at once.</summary>
    private static readonly TimeSpan HoldFor = TimeSpan.FromMilliseconds(80);

    private const uint KeyUp = 2;

    /// <inheritdoc />
    public int? ReadNumber(string key, string name) => Read(key, name) switch
    {
        int n => n,
        byte[] { Length: 4 } b => BitConverter.ToInt32(b),
        _ => null,
    };

    /// <inheritdoc />
    public string? ReadText(string key, string name) => Read(key, name) switch
    {
        string s => s,
        byte[] b => Encoding.Unicode.GetString(b).Split('\0')[0],
        _ => null,
    };

    private static object? Read(string key, string name)
    {
        using var k = Registry.CurrentUser.OpenSubKey(key);
        return k?.GetValue(name);
    }

    /// <inheritdoc />
    public void WriteNumber(string key, string name, int value)
    {
        using var k = Registry.CurrentUser.CreateSubKey(key);
        k.SetValue(name, value, RegistryValueKind.DWord);
    }

    /// <inheritdoc />
    public string? ReadLocalAppData(string relativePath)
    {
        try
        {
            var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), relativePath);
            // Its owner may be writing it.
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null; // not installed, or locked: the caller goes by the registry alone
        }
    }

    /// <inheritdoc />
    public bool IsRunning(string processName)
    {
        var found = Process.GetProcessesByName(processName);
        foreach (var p in found) p.Dispose();
        return found.Length > 0;
    }

    /// <inheritdoc />
    public int? GameInFront()
    {
        var window = GetForegroundWindow();
        if (window == IntPtr.Zero || GetWindowThreadProcessId(window, out var pid) == 0) return null;
        try
        {
            using var process = Process.GetProcessById((int)pid);
            return gameProcessNames.Contains(process.ProcessName, StringComparer.OrdinalIgnoreCase) ? (int)pid : null;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return null; // it closed in between, so it is not in front
        }
    }

    /// <inheritdoc />
    public bool IsDown(int key) => GetAsyncKeyState(key) < 0;

    /// <inheritdoc />
    public bool Press(IReadOnlyList<int> keys)
    {
        try
        {
            if (!Send(keys, 0)) return false;
            Thread.Sleep(HoldFor);
        }
        finally
        {
            Send(keys.Reverse(), KeyUp);
        }
        return true;
    }

    private static bool Send(IEnumerable<int> keys, uint flags)
    {
        var inputs = keys.Select(k => new Input { Type = 1, Keyboard = new KeyboardInput { VirtualKey = (ushort)k, Flags = flags } }).ToArray();
        return SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>()) == inputs.Length;
    }

    /// <inheritdoc />
    public string CapturesFolder
    {
        get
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
    }

    private static readonly Guid AppCaptures = new("EDC0FE71-98D8-4F4A-B920-C8DC133CB165");

    /// <summary>
    /// Win32 <c>INPUT</c> for a key event. The union is as large as its mouse member, 8 bytes more than the keyboard
    /// one; SendInput refuses any other size.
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
