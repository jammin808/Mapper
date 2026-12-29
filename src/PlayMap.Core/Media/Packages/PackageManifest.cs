using System.Buffers;
using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using PlayMap.Core.Time;

namespace PlayMap.Core.Media.Packages;

/// <summary>Why a package's list is refused: the contract's code, the place in the list ("files[3].path"; "" is all of it) and words that
/// repeat nothing the list says.</summary>
public sealed record PackageRefusal(string Code, string At, string Words)
{
    public const string
        NoManifest = "no-manifest",
        TooLong = "too-long",
        TooMany = "too-many",
        NotJson = "not-json",
        OtherKind = "other-kind",
        Newer = "newer",
        Field = "field",
        Value = "value",
        Path = "path",
        Twice = "twice",
        Disagrees = "disagrees";

    /// <summary><paramref name="row"/> stands for "[]" in <paramref name="at"/>.</summary>
    internal static PackageRefusal Of(string code, string at, int row, string words)
    {
        at = at.Replace("[]", string.Create(CultureInfo.InvariantCulture, $"[{row}]"), StringComparison.Ordinal);
        return new PackageRefusal(code, at, at.Length == 0 ? words : $"'{at}': {words}");
    }
}

/// <summary>One file a package lists: its path inside the package with '/', its size and its bytes' hash.</summary>
public readonly record struct PackageFile(string Path, long Size, string Hash);

/// <summary>One person at one size. <paramref name="Person"/> is the set's word for them ("p0001", "id-1042") and never a name.</summary>
public sealed record PackageOutput(string Person, int Width, int Height)
{
    public string Size => string.Create(CultureInfo.InvariantCulture, $"{Width}x{Height}");

    /// <summary>The folder of its pictures inside the package.</summary>
    public string Folder => $"{PackageManifest.Media}/{Person}/{Size}";
}

/// <summary>The list of a delivery package from Patterns, as far as a player goes by it. Its bytes are the package's identity.</summary>
public sealed record PackageManifest
{
    public const string FileName = "patterns-package.json";
    public const string ApprovalName = "patterns-approval.json";

    /// <summary>What stands in a package's folder while Patterns is still writing it.</summary>
    public const string UnfinishedName = "patterns-package.part";

    /// <summary>The set's own folder, its list of itself and its list of people.</summary>
    public const string Media = "media";
    public const string SetList = Media + "/" + PatternsExportList.FileName;
    public const string People = Media + "/people.csv";

    private const string HashPrefix = "sha256:";
    private const int HashDigits = 64;
    private static readonly SearchValues<char> SmallHex = SearchValues.Create("0123456789abcdef");

    /// <summary>SHA-256 of the list's bytes: the package's identity.</summary>
    public required string Hash { get; init; }

    /// <summary>Words for people: no path is made of it.</summary>
    public required string Name { get; init; }

    public required int Release { get; init; }

    /// <summary>The pictures' rate; null for stills.</summary>
    public required FrameRate? Rate { get; init; }

    /// <summary>The pictures of each output; a still has one.</summary>
    public required int Frames { get; init; }

    /// <summary>The first frame that stands still and the first of the way out, counted from 0; null where there is none.</summary>
    public required int? FirstHoldFrame { get; init; }

    public required int? FirstOutFrame { get; init; }

    public required ImmutableArray<PackageOutput> Outputs { get; init; }

    /// <summary>Every file but the list itself and the approval, in the list's order.</summary>
    public required ImmutableArray<PackageFile> Files { get; init; }

    public bool IsStill => Rate is null;

    /// <summary>Reads a list as a stranger's file. Never throws for what is in it.</summary>
    public static PackageReading Read(ReadOnlySpan<byte> bytes, CancellationToken stop = default) => new PackageManifestReader(stop).Read(bytes);

    /// <summary>Where the list that the set in the package has of itself says something else, or null. A player may go by that one and a
    /// person reads this one, so one package never says two things. <paramref name="setList"/> is that file's bytes, as listed here.</summary>
    public PackageRefusal? Disagreement(ReadOnlySpan<byte> setList, CancellationToken stop = default) =>
        new PackageManifestReader(stop).Disagreement(this, setList);

    /// <summary>One picture's path inside the package.</summary>
    public string PictureOf(PackageOutput output, int frame)
    {
        ArgumentNullException.ThrowIfNull(output);
        var name = $"{output.Folder}/{output.Person}_{output.Size}";
        return IsStill ? name + ".png" : string.Create(CultureInfo.InvariantCulture, $"{name}_{frame:D5}.png");
    }

    /// <summary>Each output's identity as a media item, in the outputs' order, from the listed hashes alone: a still's is its picture's hash,
    /// a sequence's is over every picture's name and hash in order, as the hasher of a folder of pictures makes it.</summary>
    public ImmutableArray<string> Identities()
    {
        var hashes = Files.ToDictionary(f => f.Path, f => f.Hash, StringComparer.Ordinal);
        return [.. Outputs.Select(output =>
        {
            if (IsStill)
                return hashes[PictureOf(output, 0)];
            using var all = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            for (var n = 0; n < Frames; n++)
            {
                var path = PictureOf(output, n);
                all.AppendData(Encoding.UTF8.GetBytes($"{path[(output.Folder.Length + 1)..]} {hashes[path]}\n"));
            }
            return HashPrefix + Convert.ToHexStringLower(all.GetHashAndReset());
        })];
    }

    /// <summary>The bytes of each output's pictures, in the outputs' order.</summary>
    public ImmutableArray<long> Sizes()
    {
        var sizes = Files.ToDictionary(f => f.Path, f => f.Size, StringComparer.Ordinal);
        return [.. Outputs.Select(output => Enumerable.Range(0, Frames).Sum(n => sizes[PictureOf(output, n)]))];
    }

    public static string HashOf(ReadOnlySpan<byte> bytes) => HashPrefix + Convert.ToHexStringLower(SHA256.HashData(bytes));

    /// <summary>"sha256:" and 64 small hex digits.</summary>
    public static bool IsHash(string hash)
    {
        ArgumentNullException.ThrowIfNull(hash);
        return hash.Length == HashPrefix.Length + HashDigits && hash.StartsWith(HashPrefix, StringComparison.Ordinal)
            && !hash.AsSpan(HashPrefix.Length).ContainsAnyExcept(SmallHex);
    }

    /// <summary>A hash's first twelve digits.</summary>
    public static string Digits(string hash)
    {
        ArgumentNullException.ThrowIfNull(hash);
        return hash.Substring(HashPrefix.Length, 12);
    }

    /// <summary>The same in fours, for two people to read to each other: "1a2b 3c4d 5e6f".</summary>
    public static string Short(string hash)
    {
        var digits = Digits(hash);
        return $"{digits[..4]} {digits[4..8]} {digits[8..]}";
    }
}

/// <summary>What a list's bytes say: a manifest, or why there is none, and the fields this reader passed over.</summary>
public sealed record PackageReading(PackageManifest? Manifest, PackageRefusal? Refusal, ImmutableArray<string> Unknown);
