using System.Collections.Immutable;
using System.Globalization;
using PlayMap.Core.Media;
using PlayMap.Core.Media.Packages;

namespace PlayMap.Media.Packages;

public enum PackageState
{
    /// <summary>Every file listed is there, every byte of it was read and agrees, and nothing else is there.</summary>
    Valid,

    /// <summary>The names and sizes agree. No picture was read: never enough to play by.</summary>
    Complete,

    /// <summary>It is still being written or copied.</summary>
    Unfinished,

    Differs,

    /// <summary>The list cannot be trusted as one.</summary>
    Refused,

    /// <summary>The disk did not answer, which says nothing of the package.</summary>
    Unread,
}

/// <summary>One thing that is not as listed. <paramref name="Path"/> is inside the package and safe to show; of a file that is not listed it is a
/// stranger's name, which may be a person's.</summary>
public sealed record PackageFinding(string Code, string Path)
{
    public const string
        Missing = "missing",
        Extra = "extra",
        Size = "size",
        Hash = "hash",
        Link = "link",
        /// <summary>It changed while the package was read.</summary>
        Moved = "moved",
        /// <summary>As listed, and no picture this node shows: another size than its folder's, or more in it than pixels.</summary>
        Picture = "picture";

    internal string Words => Code switch
    {
        Extra => "something is in it that is not listed",
        Missing => $"'{Path}' is not there",
        Size => $"'{Path}' has another length than listed",
        Hash => $"'{Path}' holds other bytes than listed",
        Link when Path.Length == 0 => "the folder is a link, which is not followed",
        Link => "a link is in it, which is not followed",
        Moved => $"'{Path}' changed while it was read",
        _ => $"'{Path}' is no picture of its folder's size, or holds more than pixels",
    };
}

/// <summary>How far a job over a package is, in bytes.</summary>
public readonly record struct PackageProgress(long Done, long Of);

/// <summary>What a check found.</summary>
public sealed record PackageChecked(PackageState State)
{
    /// <summary>Null where the list could not be read or is refused.</summary>
    public PackageManifest? Manifest { get; init; }

    public PackageRefusal? Refusal { get; init; }

    /// <summary>The first of them by path, <see cref="PackageCheck.Named"/> at most.</summary>
    public ImmutableArray<PackageFinding> Findings { get; init; } = [];

    /// <summary>All of them, those not named with them.</summary>
    public int Found { get; init; }

    /// <summary>What stands beside the package that says it was approved; it is approved only when the check is <see cref="PackageState.Valid"/>.</summary>
    public PackageStanding Standing { get; init; }

    /// <summary>The fields of the list this program does not know.</summary>
    public ImmutableArray<string> Unknown { get; init; } = [];

    /// <summary>The list's bytes as they were read.</summary>
    internal byte[]? List { get; init; }

    /// <summary>What was found, for a page or a journal: no path of the machine, no person, no name of a file that is not listed.</summary>
    public string Words => State switch
    {
        PackageState.Valid => "every byte is as listed",
        PackageState.Complete => "names and sizes are as listed",
        PackageState.Unfinished => "it is not whole yet",
        PackageState.Refused => $"its list is refused: {Refusal!.Words}",
        PackageState.Unread => "the disk did not give it",
        _ => Findings[0].Words + (Found == 1 ? "" : string.Create(CultureInfo.InvariantCulture, $", and {Found - 1} more")),
    };
}

/// <summary>Whether a folder is the package its list says. Nothing is written, no link is followed, and no path is asked of the disk before it was
/// found to be one a package may have. Never throws for what is in the folder or what the disk does; a stop throws.</summary>
public sealed class PackageCheck
{
    /// <summary>The most findings that are named.</summary>
    public const int Named = 20;

    /// <summary>How many things that are not listed are looked at before a folder is taken for another than the list's.</summary>
    private const int Strangers = 1_000;

    private readonly string _folder;
    private readonly PackageBytes _bytes;
    private readonly CancellationToken _stop;

    private PackageCheck(string folder, PackageBytes bytes, CancellationToken stop) => (_folder, _bytes, _stop) = (folder, bytes, stop);

    /// <summary>Names and sizes alone; the answer is never <see cref="PackageState.Valid"/>.</summary>
    public static PackageChecked Quick(string folder, CancellationToken stop = default) =>
        Run(folder, new PackageBytes(PackageDisk.Real, null, stop), whole: false, stop);

    /// <summary>Every byte, from the disk. The progress may stop it.</summary>
    public static PackageChecked Whole(string folder, Action<PackageProgress>? progress = null, CancellationToken stop = default) =>
        Run(folder, new PackageBytes(PackageDisk.Real, progress, stop), whole: true, stop);

    internal static PackageChecked Run(string folder, PackageBytes bytes, bool whole, CancellationToken stop)
    {
        try
        {
            return new PackageCheck(Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)), bytes, stop).Look(whole);
        }
        catch (Exception ex) when (PackageDisk.Refuses(ex))
        {
            return new PackageChecked(PackageState.Unread);
        }
    }

    private PackageChecked Look(bool whole)
    {
        _stop.ThrowIfCancellationRequested();
        var disk = _bytes.Disk;
        if (disk.At(_folder) is not { IsFolder: true } own)
            return new PackageChecked(PackageState.Unread);
        if (own.IsLink)
            return Differs(new PackageChecked(PackageState.Differs), [new PackageFinding(PackageFinding.Link, "")]);
        if (disk.At(Path.Combine(_folder, PackageManifest.UnfinishedName)) is not null)
            return new PackageChecked(PackageState.Unfinished);
        if (disk.At(Path.Combine(_folder, PackageManifest.FileName)) is not { } listFile || listFile is { IsFolder: true, IsLink: false })
            return new PackageChecked(PackageState.Unfinished) { Refusal = new PackageRefusal(PackageRefusal.NoManifest, "", "there is no list") };
        if (listFile.IsLink)
            return Differs(new PackageChecked(PackageState.Differs), [new PackageFinding(PackageFinding.Link, PackageManifest.FileName)]);
        if (listFile.Size > PackageLimits.ManifestBytes)
            return new PackageChecked(PackageState.Refused) { Refusal = new PackageRefusal(PackageRefusal.TooLong, "", "longer than any package's list") };

        if (_bytes.All(_folder, PackageManifest.FileName, listFile.Size) is not { } bytes)
            return Differs(new PackageChecked(PackageState.Differs), [new PackageFinding(PackageFinding.Moved, PackageManifest.FileName)]);
        var read = PackageManifest.Read(bytes, _stop);
        if (read.Manifest is not { } manifest)
            return new PackageChecked(PackageState.Refused) { Refusal = read.Refusal, Unknown = read.Unknown };
        var result = new PackageChecked(PackageState.Complete) { Manifest = manifest, List = bytes, Unknown = read.Unknown };

        var there = Walk(manifest);
        var findings = Against(manifest, there);
        if (findings.Count > 0 || !whole)
            return Differs(result with { Standing = Standing(manifest) }, findings);

        // The set's own list goes first: a player goes by it, and nothing is worth reading when the two disagree.
        var listed = manifest.Files.First(f => f.Path == PackageManifest.SetList);
        if (Disagreement(manifest, listed) is { } refusal)
            return result with { State = PackageState.Refused, Refusal = refusal };
        if (_bytes.Of == 0)
            _bytes.Of = manifest.Files.Sum(f => f.Size);
        var pictures = PackageBytes.Pictures(manifest);
        foreach (var file in manifest.Files)
        {
            if (_bytes.Read(_folder, file, pictures.GetValueOrDefault(file.Path)) is { } finding)
                findings.Add(finding);
        }
        findings.AddRange(Meanwhile(there, Walk(manifest)));
        result = result with { Standing = Standing(manifest) };
        // After the last look nobody is told how far it is, who could hold it there until what was seen is old: it is only asked whether it goes on.
        _stop.ThrowIfCancellationRequested();
        return findings.Count > 0 ? Differs(result, findings)
            : result with { State = PackageState.Valid, Standing = result.Standing == PackageStanding.Unproved ? PackageStanding.Approved : result.Standing };
    }

    /// <summary>The result with what was found, which is not as listed when that is anything.</summary>
    private static PackageChecked Differs(PackageChecked result, List<PackageFinding> findings) => findings.Count == 0 ? result : result with
    {
        State = PackageState.Differs,
        Findings = [.. findings.OrderBy(f => f.Path, StringComparer.Ordinal).Take(Named)],
        Found = findings.Count,
    };

    /// <summary>Why the package's list and its set's own do not say the same, or null; also when that one's bytes are not those listed, which the
    /// reading of every file says.</summary>
    private PackageRefusal? Disagreement(PackageManifest manifest, PackageFile listed)
    {
        // One that is too long to be such a list is refused by its length alone.
        if (listed.Size > PackageLimits.SetListBytes(manifest.Files.Length))
            return manifest.Disagreement([], _stop);
        return _bytes.Listed(_folder, listed) is { } bytes ? manifest.Disagreement(bytes, _stop) : null;
    }

    /// <summary>What an approval beside the list says. It is no file of the package: that one came or went is no difference.</summary>
    private PackageStanding Standing(PackageManifest manifest) => Approval(_bytes, _folder) switch
    {
        null => PackageStanding.None,
        [] => PackageStanding.Unreadable,
        var bytes => PackageApproval.Of(bytes, manifest.Hash),
    };

    /// <summary>The approval's bytes; empty for one that cannot be one, null where there is none.</summary>
    internal static byte[]? Approval(PackageBytes bytes, string folder)
    {
        if (bytes.Disk.At(Path.Combine(folder, PackageManifest.ApprovalName)) is not { } own)
            return null;
        return own.IsLink || own.IsFolder || own.Size > PackageLimits.ApprovalBytes ? [] : bytes.All(folder, PackageManifest.ApprovalName, own.Size) ?? [];
    }

    /// <summary>All that is in the package's folders by its path, but what a system leaves there by itself and the approval. A link and a folder that
    /// is not listed are named and not gone into, and a folder of many more things than are listed is not looked through.</summary>
    private Dictionary<string, PackageEntry> Walk(PackageManifest manifest)
    {
        var folders = Folders(manifest);
        var most = manifest.Files.Length + folders.Count + Strangers;
        var there = new Dictionary<string, PackageEntry>(StringComparer.Ordinal);
        var next = new Queue<string>([""]);
        while (next.TryDequeue(out var inside))
        {
            foreach (var entry in _bytes.Disk.In(PackageDisk.Below(_folder, inside), inside))
            {
                _stop.ThrowIfCancellationRequested();
                if (entry.Path == PackageManifest.ApprovalName || (!entry.IsFolder && !entry.IsLink && PackagePath.IsOfASystem(entry.Path.AsSpan(inside.Length))))
                    continue;
                there[entry.Path] = entry;
                if (there.Count > most)
                    return there;
                if (entry.IsFolder && !entry.IsLink && folders.Contains(entry.Path))
                    next.Enqueue(entry.Path + "/");
            }
        }
        return there;
    }

    /// <summary>Every folder a listed file is in, with those above it.</summary>
    internal static HashSet<string> Folders(PackageManifest manifest)
    {
        var folders = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in manifest.Files)
        {
            var end = file.Path.LastIndexOf('/');
            while (end > 0 && folders.Add(file.Path[..end]))
                end = file.Path.LastIndexOf('/', end - 1);
        }
        return folders;
    }

    /// <summary>What was seen against what is listed, by name and size.</summary>
    private static List<PackageFinding> Against(PackageManifest manifest, Dictionary<string, PackageEntry> there)
    {
        var findings = new List<PackageFinding>();
        var known = Folders(manifest);
        known.Add(PackageManifest.FileName);
        foreach (var file in manifest.Files)
        {
            known.Add(file.Path);
            if (!there.TryGetValue(file.Path, out var entry) || (entry.IsFolder && !entry.IsLink))
                findings.Add(new PackageFinding(PackageFinding.Missing, file.Path));
            else if (!entry.IsLink && entry.Size != file.Size)
                findings.Add(new PackageFinding(PackageFinding.Size, file.Path));
        }
        foreach (var entry in there.Values)
        {
            if (entry.IsLink)
                findings.Add(new PackageFinding(PackageFinding.Link, SequenceFrames.Shown(entry.Path)));
            else if (!known.Contains(entry.Path))
                findings.Add(new PackageFinding(PackageFinding.Extra, SequenceFrames.Shown(entry.Path)));
        }
        return findings;
    }

    /// <summary>What came, went or changed between the two looks round the reading.</summary>
    private static IEnumerable<PackageFinding> Meanwhile(Dictionary<string, PackageEntry> before, Dictionary<string, PackageEntry> after)
    {
        foreach (var (path, entry) in after)
        {
            if (!before.TryGetValue(path, out var was))
                yield return new PackageFinding(entry.IsLink ? PackageFinding.Link : PackageFinding.Extra, SequenceFrames.Shown(path));
            else if (entry.IsLink != was.IsLink || entry.IsFolder != was.IsFolder || (!entry.IsFolder && entry != was))
                yield return new PackageFinding(PackageFinding.Moved, path);
        }
        foreach (var path in before.Keys.Where(p => !after.ContainsKey(p)))
            yield return new PackageFinding(PackageFinding.Missing, path);
    }
}
