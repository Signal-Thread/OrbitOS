namespace OrbitOS.App.Services.ScreenReading;

/// <summary>A line of text read off the screen, and where it was (pixels in the picture it came from).</summary>
public readonly record struct ScreenLine(string Text, double Left, double Top, double Right, double Bottom)
{
    /// <summary>The height of its middle.</summary>
    public double Middle => (Top + Bottom) / 2;

    /// <summary>How tall it is.</summary>
    public double Height => Bottom - Top;
}

/// <summary>A part of the game's window, as fractions of its width and height.</summary>
public readonly record struct ScreenArea(double Left, double Top, double Right, double Bottom)
{
    /// <summary>
    /// Left and right are counted from the middle of the window, in window heights. For what the game keeps centred and
    /// scales with the height, such as the mobiGlas, so that it is found on a wide screen too.
    /// </summary>
    public bool FromCentre { get; init; }

    /// <summary>The size, in pixels, the longer side is brought to before the text is looked for, also when it is smaller. Small text needs more, which takes longer.</summary>
    public int Detail { get; init; } = 800;

    /// <summary>Where it is in a window of this size.</summary>
    public (int Left, int Top, int Width, int Height) In(int width, int height)
    {
        int left = X(FromCentre, Left), top = (int)(height * Top);
        return (left, top, X(FromCentre, Right) - left, (int)(height * Bottom) - top);

        int X(bool fromCentre, double x) => Math.Clamp((int)(fromCentre ? width / 2.0 + x * height : width * x), 0, width);
    }
}
