using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using SkiaSharp;

namespace OrbitOS.App.Services.ScreenReading;

/// <summary>
/// Copies a part of the game's window from the screen, as a screenshot program does, and reads the text in it. It does
/// not touch the game. The picture is only ever in memory.
/// </summary>
/// <param name="gameProcessNames">The game client's process names, without <c>.exe</c>.</param>
[SupportedOSPlatform("windows")]
public sealed class WindowsScreenReader(IReadOnlyList<string> gameProcessNames) : IScreenReader
{
    private TextRecognizer? _recognizer;

    /// <inheritdoc />
    public bool IsSupported => true;

    /// <inheritdoc />
    public IReadOnlyList<ScreenLine>? Read(ScreenArea area, Action<SKBitmap, IReadOnlyList<ScreenLine>>? look = null)
    {
        if (GameWindow() is not { } window || !GetClientRect(window, out var size)) return null;
        var corner = default(Point);
        if (!ClientToScreen(window, ref corner)) return null;
        var (left, top, width, height) = area.In(size.Right, size.Bottom);
        if (width < 100 || height < 50) return null;   // minimised
        using var picture = Copy(corner.X + left, corner.Y + top, width, height);
        var lines = (_recognizer ??= new TextRecognizer()).Read(picture, area.Detail);
        look?.Invoke(picture, lines);
        return lines;
    }

    /// <summary>The window in front when it is the game's, else null.</summary>
    private IntPtr? GameWindow()
    {
        var window = GetForegroundWindow();
        if (window == IntPtr.Zero || GetWindowThreadProcessId(window, out var pid) == 0) return null;
        try
        {
            using var process = Process.GetProcessById((int)pid);
            return gameProcessNames.Contains(process.ProcessName, StringComparer.OrdinalIgnoreCase) ? window : null;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return null; // it closed in between
        }
    }

    /// <summary>A copy of a part of the screen.</summary>
    internal static SKBitmap Copy(int x, int y, int width, int height)
    {
        IntPtr screen = IntPtr.Zero, memory = IntPtr.Zero, bitmap = IntPtr.Zero;
        var picture = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque));
        try
        {
            screen = GetDC(IntPtr.Zero);
            memory = CreateCompatibleDC(screen);
            bitmap = CreateCompatibleBitmap(screen, width, height);
            var before = SelectObject(memory, bitmap);
            var copied = BitBlt(memory, 0, 0, width, height, screen, x, y, SourceCopy);
            var error = Marshal.GetLastWin32Error();
            SelectObject(memory, before);
            if (!copied) throw new Win32Exception(error);
            // A negative height: the first row is the top one, as Skia has it.
            var format = new BitmapInfoHeader { Size = (uint)Marshal.SizeOf<BitmapInfoHeader>(), Width = width, Height = -height, Planes = 1, BitCount = 32 };
            if (GetDIBits(memory, bitmap, 0, (uint)height, picture.GetPixels(), ref format, 0) == 0) throw new Win32Exception();
            return picture;
        }
        catch
        {
            picture.Dispose();
            throw;
        }
        finally
        {
            if (bitmap != IntPtr.Zero) DeleteObject(bitmap);
            if (memory != IntPtr.Zero) DeleteDC(memory);
            if (screen != IntPtr.Zero) ReleaseDC(IntPtr.Zero, screen);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _recognizer?.Dispose();
        _recognizer = null;
    }

    private const uint SourceCopy = 0x00CC0020;

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X, Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    /// <summary>Win32 <c>BITMAPINFOHEADER</c>, with room for the one colour entry of <c>BITMAPINFO</c>.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public uint Size;
        public int Width, Height;
        public ushort Planes, BitCount;
        public uint Compression, SizeImage;
        public int XPixelsPerMeter, YPixelsPerMeter;
        public uint ColorsUsed, ColorsImportant, FirstColor;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetClientRect(IntPtr window, out Rect rect);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ClientToScreen(IntPtr window, ref Point point);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr window);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr window, IntPtr dc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr dc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int width, int height);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr dc, IntPtr item);

    [DllImport("gdi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BitBlt(IntPtr to, int x, int y, int width, int height, IntPtr from, int fromX, int fromY, uint operation);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern int GetDIBits(IntPtr dc, IntPtr bitmap, uint firstRow, uint rows, IntPtr pixels, ref BitmapInfoHeader format, uint usage);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr item);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteDC(IntPtr dc);
}
