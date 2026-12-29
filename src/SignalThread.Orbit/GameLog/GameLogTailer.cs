using System.Buffers;
using System.Text;
using SignalThread.Internal;

namespace SignalThread.Orbit.GameLog;

/// <summary>
/// Follows one Game.log by polling: each <see cref="Poll"/> reads whatever was appended since the last call
/// and returns the events it completes. Star Citizen rewrites Game.log from scratch on every launch, so a
/// file that shrinks (or whose first line changes) is treated as a new session: the tailer starts over at
/// offset 0 and reports <see cref="SessionRestarted"/>.
/// The file is opened with full sharing, briefly, on each poll; the game keeps writing undisturbed.
/// </summary>
public sealed class GameLogTailer
{
    /// <summary>The most that is read from the file at once, however much is new.</summary>
    internal const int ChunkBytes = 64 * 1024;
    /// <summary>The longest line that is held while its end is still to come. Real lines are a few KB at most.</summary>
    internal const int MaxLineBytes = 1024 * 1024;
    /// <summary>How much of the first line is compared to recognise a new log. It starts with the time of the launch.</summary>
    private const int HeadBytes = 256;

    private readonly Func<string, Stream> _open;
    private readonly GameLogParser _parser = new();
    /// <summary>
    /// The start of a line whose end has not been read yet. Bytes, not text: a poll or a chunk can end inside a UTF-8
    /// character, but a newline byte is never part of one, so only whole lines are decoded.
    /// </summary>
    private readonly ArrayBufferWriter<byte> _carry = new();
    /// <summary>How far the file has been read. Everything before it was handed to the parser, or is in <see cref="_carry"/>.</summary>
    private long _offset;
    private bool _atFirstLine = true;
    /// <summary>The current line exceeded <see cref="MaxLineBytes"/>: ignore the rest of it.</summary>
    private bool _skippingLine;
    /// <summary>The log's first line as far as it is known, with its newline, up to <see cref="HeadBytes"/>.</summary>
    private byte[] _head = [];
    /// <summary>Started over in a poll that then failed, so the caller has not been told.</summary>
    private bool _restartUnseen;

    /// <summary>Creates a tailer for <paramref name="path"/>. Nothing is read until the first <see cref="Poll"/>.</summary>
    public GameLogTailer(string path)
        : this(path, static p => new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) { }

    /// <summary>For tests: a log whose reads can be made to fail or come back short.</summary>
    internal GameLogTailer(string path, Func<string, Stream> open)
    {
        Path = path;
        _open = open;
    }

    /// <summary>The Game.log being followed.</summary>
    public string Path { get; }

    /// <summary>True when the last <see cref="Poll"/> started over because the game began a new log.</summary>
    public bool SessionRestarted { get; private set; }

    /// <summary>
    /// Why the last <see cref="Poll"/> could not open the log, or null when it could: a <see cref="FileNotFoundException"/>
    /// or <see cref="DirectoryNotFoundException"/> when there is none, anything else when it is there but not readable.
    /// </summary>
    public Exception? OpenError { get; private set; }

    /// <summary>
    /// Reads everything new and returns the events it completes. A file that is missing or cannot be opened yields
    /// nothing; <see cref="OpenError"/> says why.
    /// </summary>
    /// <remarks>
    /// The file is read in small chunks, so a large log costs memory for its events only. When reading fails part way,
    /// the events completed until then are returned and the next poll continues from there.
    /// </remarks>
    /// <exception cref="IOException">Reading failed before any event was completed. Nothing is lost: poll again.</exception>
    public IReadOnlyList<GameLogEvent> Poll()
    {
        SessionRestarted = false;
        OpenError = null;
        var events = new List<GameLogEvent>();
        Stream fs;
        try
        {
            fs = _open(Path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            OpenError = ex;
            return events;
        }

        using (fs)
        {
            try
            {
                ReadNew(fs, events);
            }
            catch (Exception ex) when (events.Count > 0 && ex is (IOException or UnauthorizedAccessException))
            {
                // Throwing would lose these events. If the error persists, the next poll has none and throws.
                LibraryFaults.Report("Game.log: read", ex);
            }
        }
        SessionRestarted = _restartUnseen;
        _restartUnseen = false;
        return events;
    }

    private void ReadNew(Stream fs, List<GameLogEvent> events)
    {
        // What is written after this is for the next poll, so a busy log cannot keep this one going.
        var end = fs.Length;
        var head = ReadHead(fs);
        // The first line may still have been incomplete the last time, so it only has to start the same.
        if (end < _offset || !head.AsSpan().StartsWith(_head))
        {
            _offset = 0;
            _carry.ResetWrittenCount();
            _atFirstLine = true;
            _skippingLine = false;
            _parser.Reset();
            _restartUnseen = true;
        }
        _head = head;
        if (end == _offset) return;

        fs.Seek(_offset, SeekOrigin.Begin);
        var buffer = new byte[(int)Math.Min(ChunkBytes, end - _offset)];
        while (_offset < end)
        {
            var n = fs.Read(buffer, 0, (int)Math.Min(buffer.Length, end - _offset));
            if (n == 0) break;
            FeedBytes(buffer.AsSpan(0, n), events);
            _offset += n;
        }
    }

    /// <summary>Feeds the lines that <paramref name="bytes"/> completes to the parser and keeps the rest for later.</summary>
    private void FeedBytes(ReadOnlySpan<byte> bytes, List<GameLogEvent> events)
    {
        while (bytes.IndexOf((byte)'\n') is var newline and >= 0)
        {
            Carry(bytes[..newline]);
            if (!_skippingLine) FeedLine(_carry.WrittenSpan, events);
            _carry.ResetWrittenCount();
            _skippingLine = false;
            _atFirstLine = false;
            bytes = bytes[(newline + 1)..];
        }
        Carry(bytes);
    }

    private void Carry(ReadOnlySpan<byte> bytes)
    {
        if (_skippingLine) return;
        if (_carry.WrittenCount + bytes.Length <= MaxLineBytes)
        {
            _carry.Write(bytes);
            return;
        }
        _carry.ResetWrittenCount();
        _skippingLine = true;
        LibraryFaults.ReportBadData("Game.log: line too long", $"A line is longer than {MaxLineBytes} bytes");
    }

    private void FeedLine(ReadOnlySpan<byte> line, List<GameLogEvent> events)
    {
        if (_atFirstLine && line.StartsWith(Encoding.UTF8.Preamble)) line = line[Encoding.UTF8.Preamble.Length..];
        events.AddRange(_parser.Feed(Encoding.UTF8.GetString(line)));
    }

    /// <summary>Polls every <paramref name="interval"/> until cancelled, handing each event to <paramref name="onEvent"/>.</summary>
    public async Task RunAsync(Action<GameLogEvent> onEvent, TimeSpan interval, CancellationToken ct)
    {
        using var timer = new PeriodicTimer(interval);
        do
        {
            foreach (var e in Poll()) onEvent(e);
        } while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false));
    }

    /// <summary>Replays a whole Game.log (or a backup from <c>logbackups</c>) and returns its events.</summary>
    public static IReadOnlyList<GameLogEvent> ReadAll(string path)
    {
        var parser = new GameLogParser();
        var events = new List<GameLogEvent>();
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(fs, Encoding.UTF8);
        while (reader.ReadLine() is { } line) events.AddRange(parser.Feed(line));
        events.AddRange(parser.Flush());
        return events;
    }

    private static byte[] ReadHead(Stream fs)
    {
        fs.Seek(0, SeekOrigin.Begin);
        var head = new byte[HeadBytes];
        var n = fs.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
        var newline = head.AsSpan(0, n).IndexOf((byte)'\n');
        return head[..(newline >= 0 ? newline + 1 : n)];
    }
}
