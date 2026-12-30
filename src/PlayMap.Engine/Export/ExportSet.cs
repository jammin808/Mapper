using System.Collections.Immutable;
using System.Text.Json;
using PlayMap.Core.Export;
using PlayMap.Core.Model;
using PlayMap.Core.Storage;

namespace PlayMap.Engine.Export;

/// <summary>A file of a set, by its bare name, and what it is of.</summary>
/// <param name="Run">The run's number, from 1.</param>
/// <param name="Note">What is weaker in it than it should be ("soft at 0:01 (27 dB)").</param>
public sealed record ExportSetFile(string Name, string Output, string OutputName, int Run, long Frames, bool Sound, long Size, string Sha256, string Note);

/// <summary>A run of a set: one GO's file on each output.</summary>
/// <param name="From">The item its GO is for, by id; <paramref name="Name"/> is what a person calls it.</param>
/// <param name="Ends">"holds", "black", "loops" or "told".</param>
public sealed record ExportSetRun(int Number, string From, string Name, double Seconds, long Frames, string Ends, string Words);

/// <summary>A run that no output has a file of.</summary>
public sealed record ExportSetSkipped(int Number, string From, string Name);

/// <summary>What a set's files have not, or have with a difference: an output that has no file, or what an output shows.</summary>
/// <param name="Out">It is in no file; else it is in them with the difference the words say.</param>
/// <param name="Runs">The runs it is of, by number; none when it is of the whole set.</param>
public sealed record ExportSetNote(string Output, string OutputName, string Words, bool Out, ImmutableArray<int> Runs);

/// <summary>A file of the library as the set was drawn from it.</summary>
public sealed record ExportSetInput(string Id, string Name, string Sha256);

/// <summary>set.json, in a set's folder: all that is known of the files beside it. No place on a machine is in it, so it is as true of a copy
/// on another.</summary>
/// <param name="Folder">The name its folder was given: one that is called otherwise is somebody's copy.</param>
/// <param name="ShowFile">What the show's file was called, for a show saved under another name keeps its id; "" when it had none.</param>
public sealed record ExportSet(int Version, string PlayMap, string Renderer, string Folder, string Show, string ShowName, string Playlist, string PlaylistName, long MadeUnixMs,
    string Rate, string Format, double UntilToldSeconds, ImmutableArray<ExportSetRun> Runs, ImmutableArray<ExportSetFile> Files, ImmutableArray<ExportSetNote> Without,
    ImmutableArray<string> NotInFiles, ImmutableArray<ExportSetInput> Inputs, ExportStamp Stamp, string ShowFile = "")
{
    public const string FileName = "set.json";

    /// <summary>The runs it has no file of.</summary>
    public ImmutableArray<ExportSetSkipped> Skipped { get; init; } = [];
    public const int Current = 1;

    /// <summary>The largest one that is read: a show of a thousand cues on eight outputs is a tenth of it.</summary>
    private const long MostBytes = 32 << 20;

    /// <summary>Whether this is a set of the show that is open: of its id, and of its file. One whose file is not beside it any more is of the file that
    /// was renamed, and one that names none is of whichever is open.</summary>
    /// <param name="folder">The show's folder.</param>
    /// <param name="file">What the show's file is called.</param>
    public bool IsOf(string folder, string show, string file) => Show == show
        && (ShowFile.Length == 0 || string.Equals(ShowFile, file, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal) || !File.Exists(Path.Combine(folder, ShowFile)));

    public string Json() => ProjectJson.SerializeEntity(this, indented: true);

    /// <summary>The set of a folder; null where there is none. Throws an <see cref="InvalidDataException"/> for one that is not whole, or names a
    /// file elsewhere: the names in it are looked for, and deleted, beside it.</summary>
    public static ExportSet? Read(string folder)
    {
        var path = Path.Combine(folder, FileName);
        var file = new FileInfo(path);
        if (!file.Exists)
            return null;
        if (file.Length > MostBytes)
            throw new InvalidDataException("its set.json is too large to be one");
        ExportSet? set;
        try
        {
            set = ProjectJson.DeserializeEntity<ExportSet>(DurableFile.ReadAllText(path));
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("its set.json does not read", ex);
        }
        return set is { Version: Current, Folder: not null, Show.Length: > 0, PlaylistName: not null, Playlist.Length: > 0, Stamp: { Media.Length: > 0, Calibration.Length: > 0, Show.Length: > 0 } }
            && ExportFormat.Find(set.Format ?? "") is not null && !set.Files.IsDefaultOrEmpty && !set.Inputs.IsDefault && !set.Runs.IsDefault
            && !set.Skipped.IsDefault && set.ShowFile is not null && Bare(set.ShowFile) && set.Files.All(f => f is { Name.Length: > 0, Output: not null } && Bare(f.Name))
            && set.Inputs.All(i => i is { Id.Length: > 0, Sha256: not null }) && set.Inputs.DistinctBy(i => i.Id).Count() == set.Inputs.Length
            ? set : throw new InvalidDataException("its set.json is not one this node reads");

        static bool Bare(string name) => name.IndexOfAny(['/', '\\', ':']) < 0 && name is not ("." or "..");
    }
}

/// <summary>What EXPORT SHOW would make: each output that has a file of a run, for every run of a playlist.</summary>
/// <param name="Refused">Why nothing is made of it; "" when it can be.</param>
/// <param name="Used">What of the library and its effect files the set is drawn from, by id.</param>
/// <param name="Judged">What decided a picture beside the show itself, for the stamp.</param>
public sealed record ExportSetPlan(Playlist List, ImmutableArray<ExportSetPlan.Run> Runs, ImmutableArray<ExportSetNote> Without, string Refused,
    ImmutableHashSet<string> Used, ImmutableArray<string> Judged)
{
    /// <summary>The runs that no output has a file of.</summary>
    public ImmutableArray<ExportSetSkipped> Skipped { get; init; } = [];

    /// <summary>The outputs it has files of, by name.</summary>
    public ImmutableArray<Output> Outputs => [.. Runs.SelectMany(r => r.Outputs).Distinct()];

    /// <param name="Number">The run's number, from 1; one that no output has a file of has none here.</param>
    /// <param name="ToldNs">How long its last item plays where that plays until told.</param>
    /// <param name="Outputs">Those with a file of it, by name; the first has its sound.</param>
    /// <param name="Moves">Something on one of them moves under its last item.</param>
    public sealed record Run(int Number, ExportRun Of, long ToldNs, long Frames, string Words, ImmutableArray<Output> Outputs, bool Moves);
}
