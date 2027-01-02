using SkiaSharp;

namespace OrbitOS.App.Services.ScreenReading;

/// <summary>Reads text off the game's window. Disposing it frees the text recognition; the next read loads it again.</summary>
public interface IScreenReader : IDisposable
{
    /// <summary>Whether this PC can do it.</summary>
    bool IsSupported { get; }

    /// <summary>
    /// The text in one part of the game's window, or null when the game is not the window in front. The picture is dropped
    /// as soon as it has been read.
    /// </summary>
    /// <param name="area">The part.</param>
    /// <param name="look">Gets the picture and its text before it is dropped, for what only its colours say. It must not keep the picture.</param>
    IReadOnlyList<ScreenLine>? Read(ScreenArea area, Action<SKBitmap, IReadOnlyList<ScreenLine>>? look = null);
}

/// <summary>Away from Windows: reads nothing.</summary>
public sealed class NoScreenReader : IScreenReader
{
    /// <inheritdoc />
    public bool IsSupported => false;

    /// <inheritdoc />
    public IReadOnlyList<ScreenLine>? Read(ScreenArea area, Action<SKBitmap, IReadOnlyList<ScreenLine>>? look = null) => null;

    /// <inheritdoc />
    public void Dispose() { }
}
