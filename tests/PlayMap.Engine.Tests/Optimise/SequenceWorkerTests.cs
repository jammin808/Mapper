using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using PlayMap.Core.Model;
using PlayMap.Engine.Optimise;
using PlayMap.Engine.Tests.Host;

namespace PlayMap.Engine.Tests.Optimise;

/// <summary>What the engine's line to the worker says of a sequence, and the worker's own refusal of a folder whose rate and pictures it does
/// not say.</summary>
public sealed class SequenceWorkerTests
{
    private static readonly WorkerJob Job = new("ojseq001", "/shows/titles", "/work/ojseq001.mov", "hap-q-alpha", "show", 0, "auto", 0.1, false)
    {
        Sequence = new WorkerSequence("60000/1001", 300, 12_345_678, "sha256:" + new string('5', 64)),
    };

    [Fact]
    public void ASequencesRateAndPicturesRideTheRunLine()
    {
        using var line = JsonDocument.Parse(WorkerProtocol.Run(Job));
        Assert.Equal(Job, WorkerProtocol.ParseRun(line.RootElement));
        // A clip's line is what it was.
        var clip = WorkerProtocol.Run(Job with { Sequence = null });
        Assert.Equal("""{"t":"run","job":"ojseq001","source":"/shows/titles","output":"/work/ojseq001.mov","to":"hap-q-alpha","quality":"show","chunks":0,"secondStage":"auto","rawBelow":0.1,"audio":false}""", clip);
        using var none = JsonDocument.Parse(clip);
        Assert.Null(WorkerProtocol.ParseRun(none.RootElement)!.Sequence);
        // One cut short names no pictures, and is no job.
        using var cut = JsonDocument.Parse(clip[..^1] + ""","sequence":{"rate":"50/1"}}""");
        Assert.Null(WorkerProtocol.ParseRun(cut.RootElement));
    }

    [Fact]
    public void WhatAVersionDoesNotKeepRidesTheDoneLine()
    {
        var q = new VersionQuality(50, 48, 3, 0);
        Assert.Equal("16-bit pictures, 8-bit version", WorkerProtocol.Parse(WorkerProtocol.Done("oj1", 5, q, "no audio", "16-bit pictures, 8-bit version"))!.Note);
        var bare = WorkerProtocol.Done("oj1", 5, q, "no audio");
        Assert.DoesNotContain("note", bare, StringComparison.Ordinal);
        Assert.Equal("", WorkerProtocol.Parse(bare)!.Note);
    }

    [FfmpegFact]
    public async Task TheWorkerTakesNoFolderWithoutItsRateAndItsPictures()
    {
        FfmpegFactAttribute.UseDefaultLibraries();
        var dir = Directory.CreateTempSubdirectory("playmap-worker-");
        var said = new ConcurrentQueue<WorkerEvent>();
        var supervisor = new OptimiseSupervisor(OptimiseRig.Options(), NullLogger.Instance);
        supervisor.Event += said.Enqueue;
        try
        {
            var folder = SequenceClips.Folder(dir.FullName, "titles", "t_0000.png", "t_0001.png");
            var output = Path.Combine(dir.FullName, "out.mov");
            Assert.True(supervisor.EnsureStarted());
            Assert.True(supervisor.Send(WorkerProtocol.Run(Job with { Source = folder, Output = output, Sequence = null })));
            Assert.True(await Eventually.TrueAsync(() => said.Any(e => e.Kind == "failed"), (int)OptimiseRig.Patience.TotalMilliseconds));
            Assert.Equal("titles is an image sequence and the job does not say its rate and its pictures", said.Single(e => e.Kind == "failed").Words);
            Assert.True(supervisor.Send(WorkerProtocol.Run(Job with { Job = "ojseq002", Source = folder, Output = output, Sequence = Job.Sequence! with { Rate = "fast" } })));
            Assert.True(await Eventually.TrueAsync(() => said.Any(e => e.Job == "ojseq002" && e.Kind == "failed"), (int)OptimiseRig.Patience.TotalMilliseconds));
            Assert.Equal("the job names no pictures at a rate (300 at \"fast\")", said.Single(e => e.Job == "ojseq002" && e.Kind == "failed").Words);
            Assert.False(File.Exists(output));
        }
        finally
        {
            await supervisor.DisposeAsync();
            dir.Delete(recursive: true);
        }
    }
}
