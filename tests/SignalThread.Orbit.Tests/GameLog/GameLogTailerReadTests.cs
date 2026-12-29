using System.Diagnostics;
using System.Text;
using SignalThread.Orbit.GameLog;

namespace SignalThread.Orbit.Tests.GameLog;

/// <summary>How the tailer reads bytes: whatever the poll boundaries, every line arrives once and intact.</summary>
public sealed class GameLogTailerReadTests
{
    private const string Header = "<2026-12-01T20:00:00.000Z> Log started on X\n";

    private readonly FakeLog _log = new();
    private readonly GameLogTailer _tailer;

    public GameLogTailerReadTests() => _tailer = new GameLogTailer("Game.log", _ => _log.Open());

    private static string Shard(string name, string end = "\n") => $"<2026-12-01T20:00:30.000Z> [Notice] <Join PU> shard[{name}]{end}";

    private string[] PollShards() => _tailer.Poll().OfType<JoinedShard>().Select(e => e.Shard).ToArray();

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void A_poll_may_end_at_any_byte(string end)
    {
        // Two-, three- and four-byte characters.
        var added = Encoding.UTF8.GetBytes(Shard("Café", end) + Shard("€𝄞", end));
        for (var cut = 0; cut <= added.Length; cut++)
        {
            var log = new FakeLog();
            var tailer = new GameLogTailer("Game.log", _ => log.Open());
            log.Append(Header);
            tailer.Poll();

            log.Append(added[..cut]);
            var events = tailer.Poll().ToList();
            log.Append(added[cut..]);
            events.AddRange(tailer.Poll());

            Assert.Equal(["Café", "€𝄞"], events.Cast<JoinedShard>().Select(e => e.Shard));
            Assert.False(tailer.SessionRestarted);
        }
    }

    [Fact]
    public void A_log_written_byte_by_byte_reads_the_same()
    {
        var events = new List<GameLogEvent>();
        foreach (var b in Encoding.UTF8.GetBytes(Header + Shard("Café", "\r\n") + Shard("€𝄞", "\r\n")))
        {
            _log.Append([b]);
            events.AddRange(_tailer.Poll());
            Assert.False(_tailer.SessionRestarted);
        }
        Assert.IsType<LogStarted>(events[0]);
        Assert.Equal(["Café", "€𝄞"], events.Skip(1).Cast<JoinedShard>().Select(e => e.Shard));
    }

    [Fact]
    public void A_byte_order_mark_does_not_hide_the_first_line()
    {
        _log.Append([0xEF, 0xBB, 0xBF]);
        Assert.Empty(_tailer.Poll());
        _log.Append(Header);
        Assert.Equal(DateTimeOffset.Parse("2026-12-01T20:00:00Z"), Assert.IsType<LogStarted>(Assert.Single(_tailer.Poll())).Timestamp);
    }

    [Theory]
    [InlineData(int.MaxValue)]
    [InlineData(1000)]   // a stream may return less than it was asked for
    public void A_large_log_is_read_in_fixed_size_chunks(int maxRead)
    {
        _log.MaxRead = maxRead;
        var names = Enumerable.Range(0, 20_000).Select(i => $"é€𝄞_{i}").ToArray();
        _log.Append(Header + string.Concat(names.Select(n => Shard(n))));
        Assert.True(_log.Length > 20 * GameLogTailer.ChunkBytes);

        Assert.Equal(names, PollShards());
        Assert.InRange(_log.LargestRequest, 1, GameLogTailer.ChunkBytes);
        Assert.Empty(_tailer.Poll());
    }

    [Fact]
    public void An_over_long_line_is_skipped_and_reported_once()
    {
        using var faults = new FaultRecorder("Game.log: line too long");
        _log.Append(Header + Shard("before") + new string('x', GameLogTailer.MaxLineBytes));
        Assert.Equal(["before"], PollShards());
        Assert.Empty(faults.Seen);

        _log.Append(new string('x', 3 * GameLogTailer.ChunkBytes));
        Assert.Empty(PollShards());
        // Still the same line, so what looks like an event in it is not one.
        _log.Append(Shard("inside") + Shard("after"));
        Assert.Equal(["after"], PollShards());
        Assert.Single(faults.Seen);
    }

    [Fact]
    public void A_line_of_the_longest_allowed_length_is_read()
    {
        using var faults = new FaultRecorder("Game.log: line too long");
        var line = Shard("long", "");
        _log.Append(Header + line + new string(' ', GameLogTailer.MaxLineBytes - line.Length) + "\n");
        Assert.Equal(["long"], PollShards());
        Assert.Empty(faults.Seen);
    }

    [Fact]
    public void A_new_log_starts_clean_when_the_old_one_ended_mid_character()
    {
        _log.Append(Header + Shard("old"));
        _log.Append(Encoding.UTF8.GetBytes(Shard("é", ""))[..^2]);
        Assert.Equal(["old"], PollShards());

        _log.Replace("<2026-12-02T20:00:00.000Z> Log started on Y\n" + Shard("new") + Shard("longer than the old log was"));
        var events = _tailer.Poll();
        Assert.True(_tailer.SessionRestarted);
        Assert.IsType<LogStarted>(events[0]);
        Assert.Equal(["new", "longer than the old log was"], events.Skip(1).Cast<JoinedShard>().Select(e => e.Shard));
    }

    [Fact]
    public void A_new_log_ends_the_skipping_of_an_over_long_line()
    {
        _log.Append(Header + new string('x', GameLogTailer.MaxLineBytes + 1));
        _tailer.Poll();
        _log.Replace(Shard("new"));
        Assert.Equal(["new"], PollShards());
        Assert.True(_tailer.SessionRestarted);
    }

    [Fact]
    public void A_new_log_is_noticed_when_the_old_first_line_was_never_finished()
    {
        _log.Append(Header[..35]);
        Assert.Empty(_tailer.Poll());
        _log.Replace("<2026-12-02T20:00:00.000Z> Log started on Y\n");
        Assert.Equal(2, Assert.IsType<LogStarted>(Assert.Single(_tailer.Poll())).Timestamp.Day);
        Assert.True(_tailer.SessionRestarted);
    }

    [Fact]
    public void A_long_first_line_that_is_still_being_written_is_not_a_new_log()
    {
        // The comparison looks at the first 256 bytes only, and here they end inside a character.
        var line = Encoding.UTF8.GetBytes(Shard(new string('é', 200)));
        for (var length = 250; length < 262; length++)
        {
            _log.Replace(line[..length]);
            Assert.Empty(_tailer.Poll());
            Assert.False(_tailer.SessionRestarted);
        }
        _log.Replace(line);
        Assert.Equal([new string('é', 200)], PollShards());
        Assert.False(_tailer.SessionRestarted);
    }

    [Fact]
    public void A_read_error_part_way_neither_drops_nor_repeats_events()
    {
        using var faults = new FaultRecorder("Game.log: read");
        var names = Enumerable.Range(0, 5_000).Select(i => $"é_{i}").ToArray();
        _log.Append(Header + string.Concat(names.Select(n => Shard(n))));

        _log.FailAt = 2 * GameLogTailer.ChunkBytes + 1;
        var first = PollShards();
        Assert.NotEmpty(first);
        Assert.Single(faults.Seen);

        // Nothing new could be read: the caller hears about it.
        Assert.Throws<IOException>(() => _tailer.Poll());

        _log.FailAt = null;
        Assert.Equal(names, first.Concat(PollShards()));
    }

    [Fact]
    public void A_restart_is_still_reported_after_a_poll_that_failed()
    {
        _log.Append(Header + Shard("old"));
        _tailer.Poll();

        _log.Replace("<2026-12-02T20:00:00.000Z> [Notice] <Join PU> " + new string('x', 300) + " shard[new]\n");
        _log.FailAt = 300;
        Assert.Throws<IOException>(() => _tailer.Poll());

        _log.FailAt = null;
        Assert.Equal(["new"], PollShards());
        Assert.True(_tailer.SessionRestarted);
        Assert.Empty(_tailer.Poll());
        Assert.False(_tailer.SessionRestarted);
    }

    /// <summary>A log in memory that tests append to, replace, and make fail.</summary>
    private sealed class FakeLog
    {
        private byte[] _bytes = [];

        /// <summary>Reading at or past this offset throws; a read that starts before it stops there.</summary>
        public long? FailAt { get; set; }
        public int MaxRead { get; set; } = int.MaxValue;
        public int LargestRequest { get; private set; }
        public long Length => _bytes.Length;

        public void Append(string text) => Append(Encoding.UTF8.GetBytes(text));
        public void Append(byte[] bytes) => _bytes = [.. _bytes, .. bytes];
        public void Replace(string text) => Replace(Encoding.UTF8.GetBytes(text));
        public void Replace(byte[] bytes) => _bytes = bytes;
        public Stream Open() => new Reader(this);

        private sealed class Reader(FakeLog log) : MemoryStream(log._bytes, writable: false)
        {
            public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

            public override int Read(Span<byte> buffer)
            {
                log.LargestRequest = Math.Max(log.LargestRequest, buffer.Length);
                var count = Math.Min(buffer.Length, log.MaxRead);
                if (log.FailAt is { } failAt)
                {
                    if (Position >= failAt) throw new IOException("The device is not ready.");
                    count = (int)Math.Min(count, failAt - Position);
                }
                // Not base.Read(Span): a derived MemoryStream sends that back to Read(byte[], int, int).
                var chunk = new byte[count];
                var n = base.Read(chunk, 0, count);
                chunk.AsSpan(0, n).CopyTo(buffer);
                return n;
            }
        }
    }

    /// <summary>Collects the library faults of one area, as an application would.</summary>
    private sealed class FaultRecorder : IObserver<DiagnosticListener>, IObserver<KeyValuePair<string, object?>>, IDisposable
    {
        private readonly string _area;
        private readonly List<IDisposable> _subscriptions = [];

        public FaultRecorder(string area)
        {
            _area = area;
            _subscriptions.Add(DiagnosticListener.AllListeners.Subscribe(this));
        }

        public List<Exception> Seen { get; } = [];

        public void OnNext(DiagnosticListener listener)
        {
            if (listener.Name == "SignalThread") _subscriptions.Add(listener.Subscribe(this));
        }

        public void OnNext(KeyValuePair<string, object?> e)
        {
            if (e.Value is KeyValuePair<string, Exception> fault && fault.Key == _area) lock (Seen) Seen.Add(fault.Value);
        }

        public void OnCompleted() { }
        public void OnError(Exception error) { }
        public void Dispose() => _subscriptions.ForEach(s => s.Dispose());
    }
}
