using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using PlayMap.Core.Media;
using PlayMap.Core.Media.Packages;
using PlayMap.Core.Storage;

namespace PlayMap.Media.Packages;

/// <summary>A package in this node's own folder. Its files were read whole when it was copied here, and not since.</summary>
/// <param name="Standing">What an approval beside it says of it; <see cref="PackageStanding.Unproved"/> for one that was only found here at the
/// start.</param>
public sealed record StoredPackage(string Folder, PackageManifest Manifest, PackageStanding Standing)
{
    /// <summary>Where an output of it is: a still's file or a sequence's folder.</summary>
    public string PlaceOf(PackageOutput output)
    {
        ArgumentNullException.ThrowIfNull(output);
        return PackageDisk.Below(Folder, Manifest.IsStill ? Manifest.PictureOf(output, 0) : output.Folder);
    }
}

/// <summary>What became of an import.</summary>
/// <param name="Package">The package here; null when it was not taken in.</param>
/// <param name="New">It was copied, and was not here before.</param>
/// <param name="ApprovalNew">An approval that came since was taken to the package that is here.</param>
/// <param name="Words">Why it was not taken in, for a reply: no path of the machine and no person.</param>
public sealed record PackageImported(StoredPackage? Package, bool New, bool ApprovalNew, string Words);

/// <summary>The packages of one node: <c>packages/</c> in its home, one folder each, named after the package and its hash. A folder with such a
/// name was copied, checked whole from this disk and only then named. One job works in it at a time; who asks for a picture waits for
/// none.</summary>
public sealed partial class PackageStore
{
    private const string UnfinishedPrefix = ".part-";
    private const int LongestName = 40;
    private const long LeftFree = 10L << 30;

    /// <summary>A virus scanner that holds a file of a folder keeps Windows from renaming it, for a moment.</summary>
    private const int LandingTries = 20;
    private static readonly TimeSpan LandingWait = TimeSpan.FromMilliseconds(250);

    private readonly string _home;
    private readonly string _root;
    private readonly PackageDisk _disk;
    private readonly Lock _job = new();

    /// <summary>Held for a change of what is known, never for a copy.</summary>
    private readonly Lock _change = new();
    private volatile Contents _contents = Contents.None;
    private volatile bool _isRead;

    public PackageStore(string home)
        : this(home, PackageDisk.Real)
    {
    }

    internal PackageStore(string home, PackageDisk disk)
    {
        _home = Path.GetFullPath(home);
        _root = Path.Combine(_home, "packages");
        _disk = disk;
    }

    /// <summary>What is here, and every place where each output of it is by its identity.</summary>
    private sealed record Contents(ImmutableArray<StoredPackage> Packages, ImmutableDictionary<string, ImmutableArray<string>> Places)
    {
        public static readonly Contents None = new([], ImmutableDictionary.Create<string, ImmutableArray<string>>(StringComparer.Ordinal));

        /// <summary>An output that two releases share stays where it was found first: what plays from there goes on.</summary>
        public Contents With(StoredPackage package)
        {
            var places = Places.ToBuilder();
            foreach (var (output, identity) in package.Manifest.Outputs.Zip(package.Manifest.Identities()))
            {
                var place = package.PlaceOf(output);
                ImmutableArray<string> known = places.TryGetValue(identity, out var found) ? found : [];
                if (!known.Contains(place))
                    places[identity] = known.Add(place);
            }
            return new Contents([.. Packages.Where(p => p.Folder != package.Folder), package], places.ToImmutable());
        }

        public Contents Without(Func<string, bool> isGone) => new([.. Packages.Where(p => !isGone(p.Folder))],
            Places.Select(p => KeyValuePair.Create(p.Key, p.Value.RemoveAll(at => isGone(at)))).Where(p => p.Value.Length > 0)
                .ToImmutableDictionary(StringComparer.Ordinal));
    }

    /// <summary>The packages here, as far as they are read. Any thread; no disk.</summary>
    public ImmutableArray<StoredPackage> Packages => _contents.Packages;

    /// <summary>Whether <see cref="Load"/> has looked: until then a package that is here may not be known yet.</summary>
    public bool IsRead => _isRead;

    /// <summary>Where the media with this identity is: a still's file or a sequence's folder. Any thread; no disk.</summary>
    public bool TryFind(string identity, [NotNullWhen(true)] out string? location)
    {
        location = _contents.Places.TryGetValue(identity, out var places) ? places[0] : null;
        return location is not null;
    }

    /// <summary>Forgets what is no longer on the disk, which it asks: on a worker. It waits for no import.</summary>
    public void ForgetGone()
    {
        lock (_change)
            _contents = _contents.Without(IsGone);
    }

    private bool IsGone(string path)
    {
        try
        {
            return _disk.At(path) is null;
        }
        catch (Exception ex) when (PackageDisk.Refuses(ex))
        {
            // A disk that does not answer says nothing is gone.
            return false;
        }
    }

    private void Add(StoredPackage package)
    {
        lock (_change)
            _contents = _contents.With(package);
    }

    /// <summary>Removes what a crash left of an import, and reads the list of every package here. Once, on a worker. A folder that is none of
    /// ours is left alone.</summary>
    public void Load(CancellationToken stop = default)
    {
        lock (_job)
        {
            try
            {
                IEnumerable<PackageEntry> all = _disk.At(_root) is { IsFolder: true } ? _disk.In(_root, "") : [];
                foreach (var entry in all.Where(e => e.IsFolder && !e.IsLink).OrderBy(e => e.Path, StringComparer.Ordinal).ToList())
                {
                    stop.ThrowIfCancellationRequested();
                    var folder = Path.Combine(_root, entry.Path);
                    if (UnfinishedName().IsMatch(entry.Path))
                        Remove(folder);
                    else if (FolderName().Match(entry.Path) is { Success: true } name && Stored(folder, stop) is { } package
                        && PackageManifest.Digits(package.Manifest.Hash) == name.Groups[1].Value)
                        Add(package);
                }
            }
            catch (Exception ex) when (PackageDisk.Refuses(ex))
            {
                // The folder cannot be listed: its packages read as not on this machine.
            }
            _isRead = true;
        }
    }

    /// <summary>A package by its list and its approval alone; null when its list is not there or is refused.</summary>
    private StoredPackage? Stored(string folder, CancellationToken stop)
    {
        try
        {
            var bytes = new PackageBytes(_disk, null, stop);
            if (_disk.At(Path.Combine(folder, PackageManifest.FileName)) is not { IsFolder: false, IsLink: false } own || own.Size > PackageLimits.ManifestBytes
                || bytes.All(folder, PackageManifest.FileName, own.Size) is not { } list || PackageManifest.Read(list, stop).Manifest is not { } manifest)
                return null;
            var standing = PackageCheck.Approval(bytes, folder) is { } approval ? PackageApproval.Of(approval, manifest.Hash) : PackageStanding.None;
            return new StoredPackage(folder, manifest, standing);
        }
        catch (Exception ex) when (PackageDisk.Refuses(ex))
        {
            // One package the disk does not give keeps no other from being found.
            return null;
        }
    }

    /// <summary>Takes a package in: looks at it, copies exactly what it lists, checks the copy whole and only then gives it its name. Any other
    /// end, a stop among them, leaves nothing. Whoever is told the progress may stop it there and then, up to the naming.</summary>
    public PackageImported Import(string folder, Action<PackageProgress>? progress = null, CancellationToken stop = default)
    {
        lock (_job)
        {
            var bytes = new PackageBytes(_disk, progress, stop);
            try
            {
                return Import(Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)), bytes, stop);
            }
            catch (Exception ex) when (PackageDisk.Refuses(ex))
            {
                return No(PackageDisk.IsFull(ex) ? "this node's disk is full" : "a disk did not give it, or did not take the copy");
            }
        }
    }

    private static string NotAsListed(string words) => $"it is not as its list says: {words}. Copy the package here again, then import it again";

    private static PackageImported No(string why) => new(null, false, false, why);

    private PackageImported Import(string source, PackageBytes bytes, CancellationToken stop)
    {
        if (_disk.At(source) is not { IsFolder: true })
            return No("there is no folder there");
        var seen = PackageCheck.Run(source, bytes, whole: false, stop);
        if (seen is not { State: PackageState.Complete, Manifest: { } manifest })
        {
            return No(seen.State switch
            {
                PackageState.Unfinished when seen.Refusal is not null =>
                    $"no {PackageManifest.FileName} is in that folder: choose the package's own folder, or wait until all of it is copied",
                PackageState.Unfinished => "it is not whole yet: import it when Patterns has finished it, or when all of it is copied",
                PackageState.Differs => NotAsListed(seen.Words),
                _ => seen.Words,
            });
        }
        var target = Path.Combine(_root, NameOf(manifest));
        if (_disk.At(target) is not null)
            return Again(source, target, seen, bytes, stop);
        if (Limit(manifest, target, _disk.FreeBytes(_home)) is { } limit)
            return No(limit);
        return Copy(source, target, seen, bytes, stop);
    }

    /// <summary>Takes back a package that was just copied here and that nothing names yet. It loses its name first, so that what a crash or a
    /// held file leaves of it is no package. One whose folder is held stays whole.</summary>
    public void TakeBack(StoredPackage package)
    {
        ArgumentNullException.ThrowIfNull(package);
        lock (_job)
        {
            var part = Unfinished();
            try
            {
                _disk.Land(package.Folder, part);
            }
            catch (Exception ex) when (PackageDisk.Refuses(ex) || ex is NotFlushedException)
            {
                // What is known follows the disk, whichever of the two names it has now.
            }
            ForgetGone();
            Remove(part);
        }
    }

    /// <summary>The name of a package's folder: what the package calls itself is words, and only the letters of it that every disk takes are
    /// used.</summary>
    internal static string NameOf(PackageManifest manifest)
    {
        var name = string.Concat(manifest.Name.Where(c => char.IsAsciiLetterOrDigit(c) || c == '-').Take(LongestName));
        return string.Create(CultureInfo.InvariantCulture, $"{(name.Length == 0 ? "package" : name)}-r{manifest.Release}-{PackageManifest.Digits(manifest.Hash)}");
    }

    [GeneratedRegex(@"\A[A-Za-z0-9-]{1,40}-r[0-9]{1,5}-([0-9a-f]{12})\z", RegexOptions.CultureInvariant)]
    private static partial Regex FolderName();

    [GeneratedRegex(@"\A\.part-[0-9a-f]{8}\z", RegexOptions.CultureInvariant)]
    private static partial Regex UnfinishedName();

    /// <summary>What keeps a package that is whole from being taken in, or null.</summary>
    /// <param name="free">The bytes free here; null when nobody can tell.</param>
    internal static string? Limit(PackageManifest manifest, string target, long? free)
    {
        if (manifest.Outputs.Length > PackageLimits.Outputs)
            return string.Create(CultureInfo.InvariantCulture, $"it has {manifest.Outputs.Length} outputs, and {PackageLimits.Outputs} are taken in at most: package fewer people or sizes");
        if (manifest.Files.Any(f => f.Path == PackageManifest.People && f.Size > PackageLimits.PeopleBytes))
            return "its list of people is larger than 4 MB";
        var longest = manifest.Files.Max(f => f.Path.Length);
        if (target.Length + 1 + longest > PackageLimits.FullPath)
            return $"its longest path would have {target.Length + 1 + longest} characters here, and Windows takes {PackageLimits.FullPath}: put the node's folder nearer the top of the drive";
        var needed = manifest.Files.Aggregate((Int128)LeftFree, (sum, f) => sum + f.Size);
        return free < needed
            ? string.Create(CultureInfo.InvariantCulture, $"the disk has {free.Value / 1e9:0.0} GB free, and it needs {(double)needed / 1e9:0.0} GB with 10 left over") : null;
    }

    private PackageImported Copy(string source, string target, PackageChecked seen, PackageBytes bytes, CancellationToken stop)
    {
        // Its two lists say the same before anything is written.
        var manifest = seen.Manifest!;
        var set = manifest.Files.First(f => f.Path == PackageManifest.SetList);
        var setList = set.Size > PackageLimits.SetListBytes(manifest.Files.Length) ? [] : bytes.Listed(source, set);
        if (setList is null)
            return No(NotAsListed(new PackageFinding(PackageFinding.Hash, set.Path).Words));
        if (manifest.Disagreement(setList, stop) is { } refusal)
            return No($"its list is refused: {refusal.Words}");

        var part = Unfinished();
        var landed = false;
        try
        {
            bytes.Of = 2 * manifest.Files.Sum(f => f.Size);
            _disk.MakeFolder(part);
            foreach (var inside in PackageCheck.Folders(manifest))
                _disk.MakeFolder(PackageDisk.Below(part, inside));
            Write(Path.Combine(part, PackageManifest.FileName), seen.List!);
            var pictures = PackageBytes.Pictures(manifest);
            foreach (var file in manifest.Files)
            {
                using var to = _disk.Create(PackageDisk.Below(part, file.Path));
                if (bytes.Read(source, file, pictures.GetValueOrDefault(file.Path), to) is { } finding)
                    return No(NotAsListed(finding.Words));
            }
            // Read when every file was, so that one given meanwhile is of what was copied.
            if (PackageCheck.Approval(bytes, source) is { Length: > 0 } approval)
                Write(Path.Combine(part, PackageManifest.ApprovalName), approval);

            var copy = PackageCheck.Run(part, bytes, whole: true, stop);
            if (copy.State != PackageState.Valid || copy.Manifest!.Hash != manifest.Hash)
                return No($"it went wrong on the way to this disk: {copy.Words}. Import it again, and look to the disk if it happens again");
            landed = Land(part, target, stop);
            return landed ? Took(new StoredPackage(target, manifest, copy.Standing), isNew: true)
                : No("another program, a virus scanner perhaps, keeps the copy from its place: import it again");
        }
        finally
        {
            if (!landed)
                Remove(part);
        }
    }

    /// <summary>The package is here: nothing is copied but an approval that came since. What is here is read whole, and is not replaced when it is
    /// damaged: a show may be playing from it.</summary>
    private PackageImported Again(string source, string target, PackageChecked seen, PackageBytes bytes, CancellationToken stop)
    {
        var name = "packages/" + Path.GetFileName(target);
        bytes.Of = seen.Manifest!.Files.Sum(f => f.Size);
        var here = PackageCheck.Run(target, bytes, whole: true, stop);
        if (here.State == PackageState.Unread)
            return No("it is here already, and this node's disk did not give all of it: import it again");
        if (here.State != PackageState.Valid)
            return No($"it is here already and damaged: {here.Words}. Stop using it, delete the folder {name} in this node's folder by hand, then import it again");
        if (here.Manifest!.Hash != seen.Manifest.Hash)
            return No($"another package has its place: {name}");
        if (here.Standing == PackageStanding.Approved || PackageCheck.Approval(bytes, source) is not { } approval
            || PackageApproval.Of(approval, here.Manifest.Hash) != PackageStanding.Unproved)
            return Took(new StoredPackage(target, here.Manifest, here.Standing), isNew: false);

        // It is written beside the packages, where a crash leaves it to the next start, and never into one.
        var part = Unfinished();
        try
        {
            _disk.MakeFolder(part);
            var written = Path.Combine(part, PackageManifest.ApprovalName);
            Write(written, approval);
            _disk.Replace(written, Path.Combine(target, PackageManifest.ApprovalName));
        }
        finally
        {
            Remove(part);
        }
        return Took(new StoredPackage(target, here.Manifest, PackageStanding.Approved), isNew: false, approvalNew: true);
    }

    private PackageImported Took(StoredPackage package, bool isNew, bool approvalNew = false)
    {
        Add(package);
        return new PackageImported(package, isNew, approvalNew, "");
    }

    /// <summary>False when the name is held against it for longer than a scanner takes.</summary>
    private bool Land(string part, string target, CancellationToken stop)
    {
        for (var n = 1; ; n++)
        {
            stop.ThrowIfCancellationRequested();
            try
            {
                _disk.Land(part, target);
                return true;
            }
            catch (NotFlushedException)
            {
                // It has its name. A power cut now could still take it, and then it is imported again.
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && !PackageDisk.IsFull(ex))
            {
                if (n == LandingTries)
                    return false;
                stop.WaitHandle.WaitOne(LandingWait);
            }
        }
    }

    private string Unfinished() => Path.Combine(_root, UnfinishedPrefix + RandomNumberGenerator.GetHexString(8, lowercase: true));

    private void Write(string path, byte[] bytes)
    {
        using var to = _disk.Create(path);
        to.Write(bytes);
    }

    private void Remove(string folder)
    {
        try
        {
            _disk.Remove(folder);
        }
        catch (Exception ex) when (PackageDisk.Refuses(ex))
        {
            // It was never made, or is held: the next start removes what is left.
        }
    }
}
