using System.Collections.Immutable;
using System.Globalization;
using System.Numerics;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Text.Unicode;
using PlayMap.Core.Time;

namespace PlayMap.Core.Media.Packages;

/// <summary>Reads a package's lists as a stranger's files, twice over their bytes: first whether it is JSON of the kind and version asked for
/// with no field given twice, then field by field. A field that is missing or of another kind and a value the version does not have are
/// refused and never filled in; an unknown field is passed over and named. No document is built, so what a list costs in memory is
/// what it lists.</summary>
internal sealed partial class PackageManifestReader(CancellationToken stop)
{
    private const string Kind = "patterns title package";
    private const string SetKind = "patterns lower thirds";
    private const string ApprovalKind = "patterns package approval";

    private readonly List<string> _unknown = [];

    /// <summary>The place in the list that is being read, for a refusal.</summary>
    private int _row;

    /// <summary>Carries a refusal out of however deep it was found.</summary>
    private sealed class RefusedException(PackageRefusal refusal) : FormatException(refusal.Words)
    {
        public PackageRefusal Refusal { get; } = refusal;
    }

    public PackageReading Read(ReadOnlySpan<byte> bytes)
    {
        try
        {
            if (bytes.Length > PackageLimits.ManifestBytes)
                throw No(PackageRefusal.TooLong, "", "longer than any package's list");
            Whole(bytes, Kind, 1);
            return new PackageReading(Manifest(bytes), null, [.. _unknown]);
        }
        catch (RefusedException ex)
        {
            return new PackageReading(null, ex.Refusal, [.. _unknown]);
        }
    }

    public PackageApproval? Approval(ReadOnlySpan<byte> bytes)
    {
        try
        {
            if (bytes.Length > PackageLimits.ApprovalBytes)
                return null;
            Whole(bytes, ApprovalKind, 1);
            var json = Start(bytes);
            var (package, at) = ("", default(DateTime));
            var seen = 0u;
            while (Next(ref json, "", ["kind", "version", "package", "by", "at"], 0, ref seen) is { } field)
            {
                switch (field)
                {
                    case "package":
                        package = Hash(ref json, field);
                        break;
                    case "by":
                        Text(ref json, field, PackageLimits.Approver);
                        break;
                    case "at":
                        if (!DateTime.TryParseExact(Text(ref json, field, PackageLimits.Text), "yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture,
                                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out at))
                            throw No(PackageRefusal.Value, field, "not a time in UTC to the second");
                        break;
                }
            }
            return new PackageApproval(package, at);
        }
        catch (RefusedException)
        {
            // Whatever breaks a rule makes it no approval; which one is nobody's to mend but by deleting the file.
            return null;
        }
    }

    public PackageRefusal? Disagreement(PackageManifest manifest, ReadOnlySpan<byte> bytes)
    {
        var noList = PackageRefusal.Of(PackageRefusal.Disagrees, "media.list", 0, "it is no list this version of a package may have");
        if (bytes.Length > PackageLimits.SetListBytes(manifest.Files.Length))
            return noList;
        try
        {
            Whole(bytes, SetKind, 2, Math.Max(PackageLimits.Rows, manifest.Files.Length), PackageLimits.SetListTokens(manifest.Files.Length));
            return Differs(manifest, bytes) is { } at ? PackageRefusal.Of(PackageRefusal.Disagrees, at, 0, "the set's own list says another") : null;
        }
        catch (RefusedException)
        {
            // Its own refusal is of the set's list, which a package's reader has one word for.
            return noList;
        }
    }

    private RefusedException No(string code, string at, string words) => new(PackageRefusal.Of(code, at, _row, words));

    private static Utf8JsonReader Json(ReadOnlySpan<byte> bytes) => new(bytes, new JsonReaderOptions { MaxDepth = PackageLimits.Depth });

    /// <summary>A reader at the first word of what <see cref="Whole"/> found to be one object.</summary>
    private static Utf8JsonReader Start(ReadOnlySpan<byte> bytes)
    {
        var json = Json(bytes);
        json.Read();
        return json;
    }

    // Is it one of ours.

    private void Whole(ReadOnlySpan<byte> bytes, string kind, int version, int mostFields = PackageLimits.Rows, long mostTokens = long.MaxValue)
    {
        try
        {
            if (!Utf8.IsValid(bytes))
                throw No(PackageRefusal.NotJson, "", "it is not text in UTF-8");
            if (mostTokens < long.MaxValue)
                Count(bytes, mostTokens);
            Head(bytes, kind, version, mostFields);
        }
        catch (JsonException)
        {
            throw No(PackageRefusal.NotJson, "", "it is not whole JSON, or goes deeper than a package's does");
        }
    }

    /// <summary>Counted before a name is kept: a megabyte of empty brackets unfolds into many.</summary>
    private void Count(ReadOnlySpan<byte> bytes, long most)
    {
        var json = Json(bytes);
        for (long n = 0; json.Read(); n++)
        {
            if (n == most)
                throw No(PackageRefusal.TooMany, "", "more words than any such list has");
            if (n % 4096 == 0)
                stop.ThrowIfCancellationRequested();
        }
    }

    /// <summary>It is JSON to its end, of this kind and version, and no object in it has a field twice. Another kind or version is said before
    /// what is wrong inside.</summary>
    private void Head(ReadOnlySpan<byte> bytes, string kind, int version, int mostFields)
    {
        var json = Json(bytes);
        var names = new HashSet<string>?[PackageLimits.Depth + 1];
        bool? isKind = null;
        string? number = null, twiceInHead = null, at = null;
        RefusedException? inside = null;
        var first = JsonTokenType.None;
        for (var n = 0; json.Read(); n++)
        {
            if (n % 4096 == 0)
                stop.ThrowIfCancellationRequested();
            if (n == 0)
                first = json.TokenType;
            if (at == "kind")
                isKind = json.TokenType == JsonTokenType.String && Is(ref json, kind);
            else if (at == "version")
                number = json.TokenType == JsonTokenType.Number ? System.Text.Encoding.ASCII.GetString(json.ValueSpan[..Math.Min(json.ValueSpan.Length, 32)]) : "";
            at = null;
            if (json.TokenType == JsonTokenType.StartObject)
            {
                // A new set after a large one: clearing costs what the set once held.
                ref var here = ref names[json.CurrentDepth + 1];
                if (here is null || here.Count > 64)
                    here = new HashSet<string>(StringComparer.Ordinal);
                else
                    here.Clear();
            }
            if (json.TokenType != JsonTokenType.PropertyName)
                continue;
            var own = names[json.CurrentDepth]!;
            if (Words(ref json) is not { } name)
                inside ??= No(PackageRefusal.Value, "", "a field whose name is no text");
            else if (own.Count >= mostFields)
                inside ??= No(PackageRefusal.TooMany, "", "an object with more fields than any package's has");
            else if (own.Add(name))
                at = json.CurrentDepth == 1 ? name : null;
            else if (json.CurrentDepth == 1 && name is "kind" or "version")
                twiceInHead ??= name;
            else
                inside ??= No(PackageRefusal.Twice, SequenceFrames.Shown(name), "given twice in one object");
        }
        if (first != JsonTokenType.StartObject)
            throw No(PackageRefusal.OtherKind, "", "it is not a package's list");
        if (twiceInHead is not null)
            throw No(PackageRefusal.Twice, twiceInHead, "given twice");
        if (isKind != true)
            throw No(PackageRefusal.OtherKind, "kind", "it is not a package's list");
        if (string.IsNullOrEmpty(number))
            throw No(PackageRefusal.Field, "version", number is null ? "not there" : "not a number");
        if (number != version.ToString(CultureInfo.InvariantCulture))
        {
            throw number == "0" || number.AsSpan().ContainsAnyExceptInRange('0', '9')
                ? No(PackageRefusal.Value, "version", "not a version")
                : No(PackageRefusal.Newer, "version", $"made by a newer Patterns: version {number}");
        }
        if (inside is not null)
            throw inside;
    }

    // Field by field.

    private PackageManifest Manifest(ReadOnlySpan<byte> bytes)
    {
        var json = Start(bytes);
        var (name, release) = ("", 0);
        MediaPart? media = null;
        SheetPart? sheet = null;
        var graphics = new List<string>();
        var files = ImmutableArray.CreateBuilder<PackageFile>();
        var seen = 0u;
        while (Next(ref json, "", ["kind", "version", "name", "release", "media", "sheet", "titles", "ograf", "fonts", "notes", "files"], 0, ref seen) is { } field)
        {
            switch (field)
            {
                case "name":
                    name = Text(ref json, field, PackageLimits.Name);
                    break;
                case "release":
                    release = (int)Number(ref json, field, 1, PackageLimits.Releases);
                    break;
                case "media":
                    media = Media(ref json);
                    break;
                case "sheet":
                    sheet = Sheet(ref json);
                    break;
                case "titles":
                    OneOf(ref json, field, TitlesFile);
                    break;
                case "ograf" when json.TokenType != JsonTokenType.Null:
                    graphics = Graphics(ref json);
                    break;
                case "fonts":
                    StartList(ref json, field);
                    for (var n = 0; Row(ref json, field, n, PackageLimits.Rows); n++)
                        Font(ref json);
                    break;
                case "notes":
                    StartList(ref json, field);
                    for (var n = 0; Row(ref json, field, n, PackageLimits.Rows); n++)
                        Text(ref json, "notes[]", PackageLimits.Text);
                    break;
                case "files":
                    StartList(ref json, field);
                    while (Row(ref json, field, files.Count, PackageLimits.Files))
                        files.Add(File(ref json));
                    break;
            }
        }
        if (PackagePath.Trouble([.. files.Select(f => f.Path)], "files[].path") is { } trouble)
            throw new RefusedException(trouble);
        var manifest = new PackageManifest
        {
            Hash = PackageManifest.HashOf(bytes),
            Name = name,
            Release = release,
            Rate = media!.Rate,
            Frames = media.Frames,
            FirstHoldFrame = media.Hold.First,
            FirstOutFrame = media.Hold.Out,
            Outputs = media.Outputs,
            Files = files.DrainToImmutable(),
        };
        Agree(manifest, sheet!, graphics);
        return manifest;
    }

    private const string TitlesFile = "desk/titles.json";

    private sealed record MediaPart(FrameRate? Rate, int Frames, (int? First, int? Out) Hold, ImmutableArray<PackageOutput> Outputs);

    private sealed record SheetPart(List<string> Pages, int People);

    private MediaPart Media(ref Utf8JsonReader json)
    {
        var (still, frames) = (false, 0);
        FrameRate? rate = null;
        (int? First, int? Out)? hold = null;
        var outputs = ImmutableArray.CreateBuilder<PackageOutput>();
        var seen = 0u;
        while (Next(ref json, "media", ["folder", "list", "as", "frames", "picture", "outputs", "rate", "hold"], 2, ref seen) is { } field)
        {
            var place = "media." + field;
            switch (field)
            {
                case "folder":
                    OneOf(ref json, place, PackageManifest.Media);
                    break;
                case "list":
                    OneOf(ref json, place, PackageManifest.SetList);
                    break;
                case "as":
                    still = OneOf(ref json, place, "sequence", "still") == "still";
                    break;
                case "frames":
                    frames = (int)Number(ref json, place, 1, PackageLimits.Frames);
                    break;
                case "picture":
                    Picture(ref json);
                    break;
                case "outputs":
                    StartList(ref json, place);
                    while (Row(ref json, place, outputs.Count, PackageLimits.People * PackageLimits.Sizes))
                        outputs.Add(Output(ref json));
                    if (outputs.Count == 0)
                        throw No(PackageRefusal.Value, place, "nobody in it");
                    break;
                case "rate":
                    rate = Rate(ref json);
                    break;
                case "hold":
                    hold = Hold(ref json);
                    break;
            }
        }
        if (still && (rate is not null || hold is not null))
            throw No(PackageRefusal.Field, rate is not null ? "media.rate" : "media.hold", "a still has none");
        if (still && frames != 1)
            throw No(PackageRefusal.Value, "media.frames", "a still is one picture");
        if (!still && rate is null)
            throw No(PackageRefusal.Field, "media.rate", "not there");
        if (hold is { } h && ((h.First is null && h.Out is null) || h.First >= frames || h.Out >= frames || h.First >= h.Out))
            throw No(PackageRefusal.Value, "media.hold", "not two of the frames, one after the other");
        return new MediaPart(rate, frames, hold ?? default, outputs.DrainToImmutable());
    }

    private FrameRate Rate(ref Utf8JsonReader json)
    {
        var (num, den) = (0, 0);
        var seen = 0u;
        while (Next(ref json, "media.rate", ["num", "den"], 0, ref seen) is { } field)
        {
            if (field == "num")
                num = (int)Number(ref json, "media.rate.num", 1, 240_000);
            else
                den = (int)Number(ref json, "media.rate.den", 1, 1001);
        }
        if (BigInteger.GreatestCommonDivisor(num, den) != 1)
            throw No(PackageRefusal.Value, "media.rate", "not in its lowest terms");
        return num >= SequenceRate.Lowest * den && num <= SequenceRate.Highest * den ? new FrameRate(num, den)
            : throw No(PackageRefusal.Value, "media.rate", "not between 1 and 240 pictures a second");
    }

    private (int? First, int? Out) Hold(ref Utf8JsonReader json)
    {
        int? first = null, last = null;
        var seen = 0u;
        while (Next(ref json, "media.hold", ["first", "out"], 0, ref seen) is { } field)
        {
            var frame = FrameOrNone(ref json, "media.hold." + field);
            if (field == "first")
                first = frame;
            else
                last = frame;
        }
        return (first, last);
    }

    private int? FrameOrNone(ref Utf8JsonReader json, string at) =>
        json.TokenType == JsonTokenType.Null ? null : (int)Number(ref json, at, 0, PackageLimits.Frames);

    /// <summary>The one form a picture has in this version.</summary>
    private void Picture(ref Utf8JsonReader json)
    {
        var seen = 0u;
        while (Next(ref json, "media.picture", ["format", "bits", "alpha", "clear", "colour", "scan"], 0, ref seen) is { } field)
        {
            var place = "media.picture." + field;
            if (field == "bits")
                Number(ref json, place, 8, 8);
            else
                OneOf(ref json, place, field switch { "format" => "png", "alpha" => "straight", "clear" => "black", "colour" => "srgb", _ => "progressive" });
        }
    }

    [GeneratedRegex(@"\A(p[0-9]{4}|id-[A-Za-z0-9][A-Za-z0-9_-]{0,39})\z", RegexOptions.CultureInvariant)]
    private static partial Regex Person();

    private PackageOutput Output(ref Utf8JsonReader json)
    {
        const string row = "media.outputs[]";
        var (folder, person, shape, width, height) = ("", "", "", 0, 0);
        var seen = 0u;
        while (Next(ref json, row, ["folder", "person", "width", "height", "shape"], 0, ref seen) is { } field)
        {
            var place = $"{row}.{field}";
            switch (field)
            {
                case "folder":
                    folder = Text(ref json, place, PackagePath.Longest);
                    break;
                case "person":
                    person = Text(ref json, place, PackageLimits.Name);
                    break;
                case "shape":
                    shape = OneOf(ref json, place, "wide", "square", "tall");
                    break;
                case "width":
                    width = (int)Number(ref json, place, PackageLimits.SmallestSide, PackageLimits.LargestSide);
                    break;
                case "height":
                    height = (int)Number(ref json, place, PackageLimits.SmallestSide, PackageLimits.LargestSide);
                    break;
            }
        }
        if (!Person().IsMatch(person))
            throw No(PackageRefusal.Value, row + ".person", "not a set's word for a person");
        if ((long)width * height > PackageLimits.LargestPixels)
            throw No(PackageRefusal.Value, row, "a picture larger than any a set has");
        if (shape != (width * 4 >= height * 5 ? "wide" : height * 4 >= width * 5 ? "tall" : "square"))
            throw No(PackageRefusal.Value, row + ".shape", "not the shape of that width and height");
        var output = new PackageOutput(person, width, height);
        return folder == output.Folder ? output : throw No(PackageRefusal.Value, row + ".folder", "not the folder of that person and size");
    }

    private SheetPart Sheet(ref Utf8JsonReader json)
    {
        var (shown, held) = (0, 0);
        var pages = new List<string>();
        var seen = 0u;
        while (Next(ref json, "sheet", ["pages", "shown", "heldBack"], 0, ref seen) is { } field)
        {
            if (field == "pages")
                pages = Paths(ref json, "sheet.pages", PackageLimits.Files);
            else if (field == "shown")
                shown = (int)Number(ref json, "sheet.shown", 0, PackageLimits.People);
            else
                held = (int)Number(ref json, "sheet.heldBack", 0, PackageLimits.People);
        }
        return pages.Count > 0 ? new SheetPart(pages, shown + held) : throw No(PackageRefusal.Value, "sheet.pages", "a contact sheet has a page");
    }

    private List<string> Graphics(ref Utf8JsonReader json)
    {
        var graphics = new List<string>();
        var seen = 0u;
        while (Next(ref json, "ograf", ["folder", "graphics"], 0, ref seen) is { } field)
        {
            if (field == "folder")
                OneOf(ref json, "ograf.folder", "ograf");
            else
                graphics = Paths(ref json, "ograf.graphics", PackageLimits.People);
        }
        return graphics;
    }

    private List<string> Paths(ref Utf8JsonReader json, string at, int most)
    {
        var paths = new List<string>();
        StartList(ref json, at);
        while (Row(ref json, at, paths.Count, most))
            paths.Add(Text(ref json, at + "[]", PackagePath.Longest));
        return paths;
    }

    /// <summary>Held to the contract and not kept: no player asks for a font.</summary>
    private void Font(ref Utf8JsonReader json)
    {
        var (from, licence) = ("", "");
        var seen = 0u;
        while (Next(ref json, "fonts[]", ["family", "style", "hash", "from", "licence"], 0, ref seen) is { } field)
        {
            var place = "fonts[]." + field;
            switch (field)
            {
                case "hash":
                    Hash(ref json, place);
                    break;
                case "from":
                    from = OneOf(ref json, place, "patterns", "system");
                    break;
                case "licence":
                    licence = OneOf(ref json, place, "OFL-1.1", "not known here");
                    break;
                default:
                    Text(ref json, place, PackageLimits.Text, empty: field == "style");
                    break;
            }
        }
        if (from == "patterns" != (licence == "OFL-1.1"))
            throw No(PackageRefusal.Value, "fonts[].licence", "not what is known of a face from there");
    }

    private PackageFile File(ref Utf8JsonReader json)
    {
        var (path, size, hash) = ("", 0L, "");
        var seen = 0u;
        while (Next(ref json, "files[]", ["path", "size", "hash"], 0, ref seen) is { } field)
        {
            if (field == "path")
                path = Text(ref json, "files[].path", PackagePath.Longest, code: PackageRefusal.Path);
            else if (field == "size")
                size = Number(ref json, "files[].size", 0, PackageLimits.Number);
            else
                hash = Hash(ref json, "files[].hash");
        }
        return new PackageFile(path, size, hash);
    }

    // What the parts say of each other.

    /// <summary>Everything the list speaks of is one of its files, and each output has its pictures from the first to the last and no
    /// others.</summary>
    private void Agree(PackageManifest m, SheetPart sheet, List<string> graphics)
    {
        var listed = m.Files.Select(f => f.Path).ToHashSet(StringComparer.Ordinal);
        There(PackageManifest.SetList, "media.list", 0);
        There(TitlesFile, "titles", 0);
        Below(sheet.Pages, "sheet.pages[]", "sheet/", ".png");
        Below(graphics, "ograf.graphics[]", "ograf/", ".ograf.json");

        var people = m.Outputs.Select(o => o.Person).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        if (people > PackageLimits.People)
            throw No(PackageRefusal.TooMany, "media.outputs", "more people than a package has");
        if (m.Outputs.Select(o => (o.Width, o.Height)).Distinct().Count() > PackageLimits.Sizes)
            throw No(PackageRefusal.TooMany, "media.outputs", "more sizes than a package has");
        if (sheet.People != people)
            throw No(PackageRefusal.Disagrees, "sheet", "its people are not as many as the pictures'");

        var counts = m.Files.CountBy(f => f.Path[..Math.Max(0, f.Path.LastIndexOf('/'))], StringComparer.Ordinal).ToDictionary(StringComparer.Ordinal);
        var outputs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (_row = 0; _row < m.Outputs.Length; _row++)
        {
            var output = m.Outputs[_row];
            if (!outputs.Add(output.Folder))
                throw No(PackageRefusal.Twice, "media.outputs[]", "one person at one size twice");
            // Counted first: only a folder of that many files is gone through name by name.
            if (counts.GetValueOrDefault(output.Folder) != m.Frames || !Enumerable.Range(0, m.Frames).All(n => listed.Contains(m.PictureOf(output, n))))
                throw No(PackageRefusal.Disagrees, "media.outputs[]", "its files are not its pictures, from the first to the last and no others");
        }

        void There(string path, string at, int row)
        {
            _row = row;
            if (!listed.Contains(path))
                throw No(PackageRefusal.Disagrees, at, "not one of the files");
        }

        void Below(List<string> paths, string at, string begins, string ends)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < paths.Count; i++)
            {
                There(paths[i], at, i);
                if (!paths[i].StartsWith(begins, StringComparison.Ordinal) || !paths[i].EndsWith(ends, StringComparison.Ordinal))
                    throw No(PackageRefusal.Value, at, $"not a '{ends}' in '{begins}'");
                if (!seen.Add(paths[i]))
                    throw No(PackageRefusal.Twice, at, "there twice");
            }
        }
    }

    /// <summary>The first place where the set's own list says something else than the manifest, or null.</summary>
    private string? Differs(PackageManifest m, ReadOnlySpan<byte> bytes)
    {
        const string below = PackageManifest.Media + "/";
        var files = m.Files.Where(f => f.Path.StartsWith(below, StringComparison.Ordinal) && f.Path != PackageManifest.SetList)
            .ToDictionary(f => f.Path[below.Length..], f => f.Size, StringComparer.Ordinal);
        string[] sizes = [.. m.Outputs.Select(o => o.Size).Distinct()];
        string[] people = [.. m.Outputs.Select(o => o.Person).Distinct()];
        var rate = m.Rate is not { } r ? null : r.Denominator == 1 ? r.Numerator.ToString(CultureInfo.InvariantCulture) : SequenceRate.Word(r);

        // A still's list has no hold, and says a rate that plays nothing.
        var known = m.IsStill ? (string[])["kind", "version", "as", "rate", "frames", "sizes", "people", "files"]
            : ["kind", "version", "as", "rate", "frames", "sizes", "people", "files", "firstHoldFrame", "firstOutFrame"];
        var differs = new SortedSet<int>();
        string[] places = ["media.as", "media.rate", "media.frames", "media.hold", "media.outputs", "files"];
        var json = Start(bytes);
        var seen = 0u;
        while (Next(ref json, "", known, 0, ref seen) is { } field)
        {
            var (place, same) = field switch
            {
                "as" => (0, OneOf(ref json, field, "sequence", "still") == "still" == m.IsStill),
                "rate" => (1, Text(ref json, field, PackageLimits.Text) == (rate ?? "") || m.IsStill),
                "frames" => (2, Number(ref json, field, 0, PackageLimits.Number) == m.Frames),
                "firstHoldFrame" => (3, FrameOrNone(ref json, field) == m.FirstHoldFrame),
                "firstOutFrame" => (3, FrameOrNone(ref json, field) == m.FirstOutFrame),
                "sizes" => (4, Same(ref json, field, sizes)),
                "people" => (4, Same(ref json, field, people)),
                "files" => (5, SameFiles(ref json, files)),
                _ => (0, true),
            };
            if (!same)
                differs.Add(place);
        }
        return differs.Count == 0 ? null : places[differs.Min];
    }

    /// <summary>The list is these words in this order. It is read to its end either way.</summary>
    private bool Same(ref Utf8JsonReader json, string at, string[] words)
    {
        StartList(ref json, at);
        var (n, same) = (0, true);
        for (; Row(ref json, at, n, int.MaxValue); n++)
            same &= Text(ref json, at + "[]", PackageLimits.Text) is var word && n < words.Length && word == words[n];
        return same && n == words.Length;
    }

    /// <summary>The object's names and sizes are these files and no others; <see cref="Head"/> saw that no name stands twice.</summary>
    private bool SameFiles(ref Utf8JsonReader json, Dictionary<string, long> files)
    {
        if (json.TokenType != JsonTokenType.StartObject)
            throw No(PackageRefusal.Field, "files", "not an object");
        var (n, same) = (0, true);
        for (; json.Read() && json.TokenType != JsonTokenType.EndObject; n++)
        {
            var known = files.TryGetValue(json.GetString()!, out var size);
            json.Read();
            same &= Number(ref json, "files", 0, PackageLimits.Number) == size && known;
        }
        return same && n == files.Count;
    }

    // One value.

    /// <summary>The next field of an object that is known, with the reader at its value; null at the object's end, when all but the last
    /// <paramref name="optional"/> of them have been there. An unknown field is passed over and named.</summary>
    /// <param name="seen">0 before the first; which fields were there.</param>
    private string? Next(ref Utf8JsonReader json, string at, scoped ReadOnlySpan<string> fields, int optional, ref uint seen)
    {
        const uint begun = 1u << 31;
        if ((seen & begun) == 0 && json.TokenType != JsonTokenType.StartObject)
            throw No(PackageRefusal.Field, at, "not an object");
        seen |= begun;
        var under = at.Length == 0 ? "" : at + ".";
        while (json.Read() && json.TokenType != JsonTokenType.EndObject)
        {
            for (var i = 0; i < fields.Length; i++)
            {
                if (!json.ValueTextEquals(fields[i]))
                    continue;
                seen |= 1u << i;
                json.Read();
                return fields[i];
            }
            var name = under + SequenceFrames.Shown(json.GetString()!);
            if (_unknown.Count < PackageLimits.Unknown && !_unknown.Contains(name))
                _unknown.Add(name);
            json.Read();
            json.Skip();
        }
        for (var i = 0; i < fields.Length - optional; i++)
        {
            if ((seen & (1u << i)) == 0)
                throw No(PackageRefusal.Field, under + fields[i], "not there");
        }
        return null;
    }

    private void StartList(ref Utf8JsonReader json, string at)
    {
        if (json.TokenType != JsonTokenType.StartArray)
            throw No(PackageRefusal.Field, at, "not a list");
    }

    /// <summary>Goes to the next row of a list that has had <paramref name="count"/>; false at its end.</summary>
    private bool Row(ref Utf8JsonReader json, string at, int count, int most)
    {
        stop.ThrowIfCancellationRequested();
        _row = count;
        json.Read();
        if (json.TokenType == JsonTokenType.EndArray)
            return false;
        return count < most ? true : throw No(PackageRefusal.TooMany, at, string.Create(CultureInfo.InvariantCulture, $"more than {most}"));
    }

    /// <summary>A whole number in digits alone: "3.0", "1e3" and "-0" are whole to one program and not to another.</summary>
    private long Number(ref Utf8JsonReader json, string at, long least, long most)
    {
        if (json.TokenType != JsonTokenType.Number)
            throw No(PackageRefusal.Field, at, "not a number");
        if (!json.ValueSpan.ContainsAnyExceptInRange((byte)'0', (byte)'9') && json.TryGetInt64(out var n) && n >= least && n <= most)
            return n;
        throw No(PackageRefusal.Value, at, string.Create(CultureInfo.InvariantCulture, $"not a whole number in digits alone, from {least} to {most}"));
    }

    /// <summary>A text with nothing in it that shows as something else than it is.</summary>
    private string Text(ref Utf8JsonReader json, string at, int longest, bool empty = false, string code = PackageRefusal.Value)
    {
        if (json.TokenType != JsonTokenType.String)
            throw No(PackageRefusal.Field, at, "not a text");
        // Six bytes is the longest a character is written with: no text of a hundred megabytes is made to be refused.
        var text = json.ValueSpan.Length > longest * 6L ? null : Words(ref json);
        if (text is null || text.Length > longest || (text.Length == 0 && !empty))
            throw No(code, at, string.Create(CultureInfo.InvariantCulture, $"not a text of {(empty ? 0 : 1)} to {longest} characters"));
        return text.Any(c => char.IsControl(c) || Turns(c)) ? throw No(code, at, "a control character or a mark that turns a line round is in it") : text;
    }

    private static bool Turns(char c) => c is (>= '\u202A' and <= '\u202E') or (>= '\u2066' and <= '\u2069') or '\u2028' or '\u2029';

    private string Hash(ref Utf8JsonReader json, string at)
    {
        var hash = Text(ref json, at, PackageLimits.Text);
        return PackageManifest.IsHash(hash) ? hash : throw No(PackageRefusal.Value, at, "not 'sha256:' and 64 small hex digits");
    }

    private string OneOf(ref Utf8JsonReader json, string at, params ReadOnlySpan<string> words)
    {
        if (json.TokenType != JsonTokenType.String)
            throw No(PackageRefusal.Field, at, "not a text");
        foreach (var word in words)
        {
            if (Is(ref json, word))
                return word;
        }
        throw No(PackageRefusal.Value, at, $"not '{string.Join("' or '", words)}'");
    }

    /// <summary>The text is this one. One written with escapes may hold half of a surrogate pair, which the reader's own comparing throws
    /// at.</summary>
    private static bool Is(ref Utf8JsonReader json, string word) =>
        json.ValueSpan.Length <= word.Length * 6L && Words(ref json) == word;

    /// <summary>The token's text, or null where it holds half of a surrogate pair.</summary>
    private static string? Words(ref Utf8JsonReader json)
    {
        try
        {
            return json.GetString();
        }
        catch (InvalidOperationException)
        {
            // It parses as JSON and is no text.
            return null;
        }
    }
}
