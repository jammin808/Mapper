using System.Collections.Immutable;
using System.Text.Json;
using PlayMap.Core.Export;
using PlayMap.Core.Model;

namespace PlayMap.Engine.Export;

/// <summary>An export worker's request file: what to draw, for how many frames, and each output's file, by its bare name, in the order of
/// the request's outputs. Every file is written beside the request, so the worker writes nowhere else. What it says on the way is
/// the optimise worker's own lines (<see cref="Optimise.WorkerProtocol"/>): progress and held of the whole, done of each output.</summary>
public sealed record ExportJob(ExportRequest Request, long Frames, ImmutableArray<string> Files)
{
    /// <summary>The words before the request file's path on the worker's command line.</summary>
    public const string Word = "export-worker";

    /// <summary>The kind of its files (<see cref="ExportFormat.Id"/>).</summary>
    public string Format { get; init; } = ExportFormat.HapQ.Id;

    public void Write(string path) => File.WriteAllText(path, ProjectJson.SerializeEntity(this));

    /// <summary>The job of a request file; one that is not whole, or names a file elsewhere, is refused.</summary>
    public static ExportJob Read(string path)
    {
        ExportJob job;
        try
        {
            job = ProjectJson.DeserializeEntity<ExportJob>(File.ReadAllText(path));
        }
        catch (JsonException ex)
        {
            throw new ExportException("the request file does not read: " + ex.Message, ex);
        }
        if (job is not { Request: { Project.Length: > 0, NodeId.Length: > 0, Rate.IsValid: true } request, Frames: > 0 }
            || request.Files.IsDefault || request.Starts.IsDefault || request.Outputs.IsDefaultOrEmpty || job.Files.IsDefault
            || job.Files.Length != request.Outputs.Length)
            throw new ExportException("the request file does not say its show, its frames and a file for each output");
        if (ExportFormat.Find(job.Format ?? "") is not { } format)
            throw new ExportException($"the request file asks for a kind of file this worker does not make: '{job.Format}'");
        if (job.Files.FirstOrDefault(f => f.Length == 0 || Path.GetFileName(f) != f || !f.EndsWith(format.Ending, StringComparison.OrdinalIgnoreCase)) is { } elsewhere)
            throw new ExportException($"'{elsewhere}' is not the name of a {format.Ending} beside the request");
        return job.Files.Distinct(StringComparer.OrdinalIgnoreCase).Count() == job.Files.Length ? job
            : throw new ExportException("two outputs would be written to one file");
    }
}
