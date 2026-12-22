using PlayMap.Core.Fleet;
using PlayMap.Core.Machine;

namespace PlayMap.Core.Tests.Machine;

/// <summary>The heartbeat's record: its layout word by word, what is written read back whole, a record half written or of another layout
/// read as nothing in at most four tries, the sequence's wrap, a reader beside a writer at full speed never given words of two records,
/// and the pen that says when the shown frames last changed.</summary>
public sealed class EngineBeatTests
{
    private static readonly EngineBeatRecord One = new(4120, 111, 222, 333, 99, 2, GpuPhase.Running, 7);

    [Fact]
    public void TheRecordIsEightWordsAndReadsBackWhole()
    {
        Assert.Equal(64, EngineBeat.Bytes);
        var words = new long[EngineBeat.Words];
        Assert.False(EngineBeat.TryRead(words, out _));   // never written
        EngineBeat.Write(words, One);
        Assert.Equal([2L, (2L << 32) | 4120, 111, 222, 333, 99, (1L << 32) | (long)GpuPhase.Running, 7], words);
        Assert.True(EngineBeat.TryRead(words, out var read));
        Assert.Equal(One, read);
    }

    [Theory]
    [InlineData(int.MaxValue, GpuPhase.Unknown, -1L)]
    [InlineData(int.MinValue, GpuPhase.Rebuilding, long.MinValue)]
    [InlineData(-1, GpuPhase.Starting, long.MaxValue)]
    public void EveryValueReadsBack(int pid, GpuPhase phase, long number)
    {
        var words = new long[EngineBeat.Words];
        var record = new EngineBeatRecord(pid, number, number, number, number, pid, phase, number);
        EngineBeat.Write(words, record);
        Assert.True(EngineBeat.TryRead(words, out var read));
        Assert.Equal(record, read);
    }

    [Fact]
    public void AnOddSequenceIsNotSeenAndTheNextWriteMakesTheRecordWhole()
    {
        var words = new long[EngineBeat.Words];
        EngineBeat.Write(words, One);
        words[0]++;   // a writer that ended inside a record
        Assert.False(EngineBeat.TryRead(words, out var none));
        Assert.Equal(default, none);
        EngineBeat.Write(words, One with { Frames = 223 });
        Assert.Equal(0, words[0] & 1);
        Assert.True(EngineBeat.TryRead(words, out var read));
        Assert.Equal(223, read.Frames);
    }

    [Fact]
    public void AnotherLayoutIsNotRead()
    {
        var words = new long[EngineBeat.Words];
        EngineBeat.Write(words, One);
        words[6] += 1L << 32;
        Assert.False(EngineBeat.TryRead(words, out _));
    }

    [Fact]
    public void TheSequenceWrapsAndStaysEven()
    {
        var words = new long[EngineBeat.Words];
        words[0] = long.MaxValue - 1;
        EngineBeat.Write(words, One);
        Assert.Equal(long.MinValue, words[0]);
        Assert.True(EngineBeat.TryRead(words, out _));
        words[0] = -2;
        EngineBeat.Write(words, One);
        Assert.Equal(0, words[0]);
        Assert.True(EngineBeat.TryRead(words, out var read));
        Assert.Equal(One, read);
    }

    [Fact]
    public void AReaderBesideAWriterAtFullSpeedIsNeverGivenWordsOfTwoRecords()
    {
        using var memory = EngineBeatMemory.InProcess();
        var stop = false;
        var writer = new Thread(() =>
        {
            for (var i = 1L; !Volatile.Read(ref stop); i++)
                EngineBeat.Write(memory.Words, new EngineBeatRecord((int)i, i, i, i, i, (int)i, GpuPhase.Running, i));
        }) { IsBackground = true };
        writer.Start();
        long seen = 0, torn = 0, last = 0;
        try
        {
            var until = Environment.TickCount64 + 1000;
            while (Environment.TickCount64 < until)
            {
                if (!EngineBeat.TryRead(memory.Words, out var r))
                    continue;
                seen++;
                if (r != new EngineBeatRecord((int)r.Stamp, r.Stamp, r.Stamp, r.Stamp, r.Stamp, (int)r.Stamp, GpuPhase.Running, r.Stamp) || r.Stamp < last)
                    torn++;
                last = r.Stamp;
            }
        }
        finally
        {
            Volatile.Write(ref stop, true);
            writer.Join();
        }
        Assert.Equal(0, torn);
        Assert.True(seen > 0, "no record was read whole beside the writer");
    }

    [Fact]
    public void ThePenStampsEachFrameAndSaysWhenTheShownFramesLastChanged()
    {
        using var memory = EngineBeatMemory.InProcess();
        var now = 0L;
        var pen = new EngineBeatWriter(memory, 42, () => now);
        EngineBeatRecord At(long counter, long shown, int open, GpuPhase phase = GpuPhase.Running)
        {
            now = counter;
            pen.Frame(counter, shown, open, phase, 3);
            Assert.True(EngineBeat.TryRead(memory.Words, out var r));
            return r;
        }
        Assert.Equal(new EngineBeatRecord(42, 10, 10, 5, 10, 1, GpuPhase.Running, 3), At(10, 5, 1));
        Assert.Equal(new EngineBeatRecord(42, 20, 20, 5, 10, 1, GpuPhase.Running, 3), At(20, 5, 1));
        Assert.Equal(30, At(30, 6, 1).ShownChanged);
        Assert.Equal(40, At(40, 6, 2).ShownChanged);   // another output opened
        Assert.Equal(new EngineBeatRecord(42, 50, 50, 6, 40, 2, GpuPhase.Unknown, 3), At(50, 6, 2, GpuPhase.Unknown));
    }

    [Fact]
    public void AFrameOfTheHeartbeatAllocatesNothing()
    {
        using var memory = EngineBeatMemory.InProcess();
        var pen = new EngineBeatWriter(memory, 42);
        pen.Frame(0, 0, 1, GpuPhase.Running, 0);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 1; i <= 10_000; i++)
            pen.Frame(i, i, 1, GpuPhase.Running, 0);
        Assert.Equal(before, GC.GetAllocatedBytesForCurrentThread());
    }

    [Fact]
    public void MemoryLetGoOfIsRefusedNotWritten()
    {
        var memory = EngineBeatMemory.InProcess();
        memory.Dispose();
        memory.Dispose();
        Assert.Throws<ObjectDisposedException>(() => EngineBeat.Write(memory.Words, One));
    }
}
