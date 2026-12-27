namespace OrbitOS.App.Services.Replay;

/// <summary>What the replay recorders need from Windows. Registry keys are under <c>HKEY_CURRENT_USER</c>.</summary>
public interface IReplayPc
{
    /// <summary>A number, stored as a DWORD or as 4 bytes (NVIDIA's way). Null: not there, or something else.</summary>
    int? ReadNumber(string key, string name);

    /// <summary>A text, stored as a string or as UTF-16 bytes (NVIDIA's way). Null: not there, or something else.</summary>
    string? ReadText(string key, string name);

    /// <summary>Writes a DWORD.</summary>
    void WriteNumber(string key, string name, int value);

    /// <summary>A file in the user's local app data folder, or null when it cannot be read.</summary>
    string? ReadLocalAppData(string relativePath);

    /// <summary>Whether a process with this name (no <c>.exe</c>) is running.</summary>
    bool IsRunning(string processName);

    /// <summary>The game's process id while its window is in front, else null.</summary>
    int? GameInFront();

    /// <summary>Whether a key is held right now, by virtual-key code.</summary>
    bool IsDown(int key);

    /// <summary>Presses the keys together and lets go. False: Windows refused.</summary>
    bool Press(IReadOnlyList<int> keys);

    /// <summary>The Xbox Game Bar's folder for clips, which the player can move.</summary>
    string CapturesFolder { get; }
}
