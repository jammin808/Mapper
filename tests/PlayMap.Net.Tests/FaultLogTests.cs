using PlayMap.Net.Http;

namespace PlayMap.Net.Tests;

/// <summary>A fault that comes back many times a second is a line at once and then a line a minute, which says how many there were.</summary>
public sealed class FaultLogTests
{
    [Fact]
    public void ARepeatedFaultIsSaidAtOnceAndThenOnceAMinuteWithItsCount()
    {
        var time = new ManualTime();
        var kept = new KeptLines();
        var log = new FaultLog(kept, time);
        for (var i = 0; i < 300; i++)
        {
            log.Say(new InvalidOperationException("a reader's bug"), "STATE");
            time.Advance(TimeSpan.FromMilliseconds(200));
        }
        Assert.Equal(["STATE could not be written (faults since this was last said: 1); it is asked for again."], kept.Warnings);
        log.Say(new InvalidOperationException("a reader's bug"), "STATE");
        Assert.Equal("STATE could not be written (faults since this was last said: 300); it is asked for again.", kept.Warnings.Last());
        Assert.Equal(2, kept.Lines.Count);

        // One that comes after a quiet minute is said at once again.
        time.Advance(FaultLog.Every);
        log.Say(new InvalidOperationException("another"), "STATE");
        Assert.Equal("STATE could not be written (faults since this was last said: 1); it is asked for again.", kept.Warnings.Last());
    }
}
