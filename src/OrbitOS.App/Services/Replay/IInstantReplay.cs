using System.Runtime.InteropServices;

namespace OrbitOS.App.Services.Replay;

/// <summary>Whether Windows was asked to save the replay.</summary>
public enum ReplayRequest
{
    /// <summary>The shortcut was pressed.</summary>
    Sent,
    /// <summary>Star Citizen is not the window in front, so Windows would have saved something else.</summary>
    GameNotInFront,
    /// <summary>Shift or Ctrl is held, which would make it a different shortcut. Try again shortly.</summary>
    KeysHeld,
    /// <summary>Windows refused the key press.</summary>
    Blocked,
}

/// <summary>Asks the operating system to keep the last moments of gameplay it has been recording.</summary>
public interface IInstantReplay
{
    /// <summary>Whether this PC has an instant replay to save.</summary>
    bool IsSupported { get; }

    /// <summary>Asks for the replay to be saved. Returns at once; the clip is written a little later.</summary>
    ReplayRequest Request();

    /// <summary>Whether a clip has been written since <paramref name="since"/>.</summary>
    bool HasClipSince(DateTimeOffset since);
}

/// <summary>No instant replay: every platform but Windows.</summary>
public sealed class NullInstantReplay : IInstantReplay
{
    /// <summary>The one instance.</summary>
    public static NullInstantReplay Instance { get; } = new();

    /// <summary>The Xbox Game Bar on Windows, nothing elsewhere.</summary>
    public static IInstantReplay CreateForPlatform(IReadOnlyList<string> gameProcessNames)
        => RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? new GameBarReplay(gameProcessNames) : Instance;

    /// <inheritdoc />
    public bool IsSupported => false;

    /// <inheritdoc />
    public ReplayRequest Request() => ReplayRequest.Blocked;

    /// <inheritdoc />
    public bool HasClipSince(DateTimeOffset since) => false;
}
