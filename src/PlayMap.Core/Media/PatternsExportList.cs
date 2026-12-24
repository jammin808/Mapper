using System.Buffers;
using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using PlayMap.Core.Time;

namespace PlayMap.Core.Media;

/// <summary>The list Patterns writes last beside a set of lower thirds, as one folder of its pictures reads it: the rate they were made at
/// and the pictures that folder holds, each with its size. It is a claim by a file beside the pictures: it gives a rate and it refuses a
/// set that is not whole, and no path in it is ever opened. A list this cannot read, or that another tool or a later version wrote, is not
/// used, and says why; the pictures are not refused for it. A field this does not know is passed over wherever it stands, and no order
/// is taken for granted: version 2 says the rate, the kind and the files as version 1 does, among more. Pure: bytes in, and an answer
/// out.</summary>
public sealed record PatternsExportList
{
    /// <summary>The list, written after everything it names.</summary>
    public const string FileName = "patterns-export.json";

    /// <summary>What stands in a set's folder while Patterns is still writing it.</summary>
    public const string UnfinishedName = "patterns-export.part";

    /// <summary>The most bytes Patterns writes one in; a longer file is not read on.</summary>
    public const long MostBytes = 256_000_000;

    /// <summary>The longest word or path in one, in bytes as they are written.</summary>
    private const int LongestToken = 16 * 1024;

    private const string Kind = "patterns lower thirds";
    private const int OldestVersion = 1;
    private const int NewestVersion = 2;

    /// <summary>The pictures' rate; null when the set is stills, or the list is not used.</summary>
    public FrameRate? Rate { get; private init; }

    /// <summary>The files the list names in the folder it was read for, with their sizes, in its order: the pictures, and in the set's own
    /// folder what else Patterns wrote there. Files of a folder within it belong to other sequences and are left out.</summary>
    public ImmutableArray<(string Name, long Size)> Files { get; private init; } = [];

    /// <summary>Why the list is not used, in words; "" when it is.</summary>
    public string Unused { get; private init; } = "";

    /// <summary>Reads a list for the pictures in <paramref name="folder"/>, which is written from the list's own folder with forward
    /// slashes ("p0001/1920x1080"; "" is the list's own). The bytes are read as they come and only that folder's names are kept.
    /// <paramref name="ignoreCase"/> is the disk's own rule for names.</summary>
    public static PatternsExportList Read(Stream stream, string folder, bool ignoreCase = false)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(folder);
        var walk = new Walk(folder.Length == 0 ? "" : folder + "/", ignoreCase);
        var buffer = ArrayPool<byte>.Shared.Rent(4 * LongestToken);
        try
        {
            var state = new JsonReaderState();
            long total = 0;
            var held = 0;
            for (var final = false; !final;)
            {
                var read = stream.Read(buffer, held, buffer.Length - held);
                final = read == 0;
                total += read;
                held += read;
                if (total > MostBytes)
                    return NotUsed("it is larger than 256 MB");
                var reader = new Utf8JsonReader(buffer.AsSpan(0, held), final, state);
                while (reader.Read())
                {
                    if (walk.Take(ref reader) is { } why)
                        return NotUsed(why);
                }
                state = reader.CurrentState;
                var used = (int)reader.BytesConsumed;
                held -= used;
                if (held > LongestToken)
                    return NotUsed("a word in it is too long");
                buffer.AsSpan(used, held).CopyTo(buffer);
            }
            return walk.Done();
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            // InvalidOperationException is the reader's word for text that is no UTF-8.
            return NotUsed("it cannot be read");
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>What a folder lacks of what the list names there, in words; "" when every picture is there with its size.
    /// <paramref name="here"/> is the folder as it was listed: its files' names and sizes.</summary>
    public string Lacks(IReadOnlyDictionary<string, long> here)
    {
        ArgumentNullException.ThrowIfNull(here);
        var words = "";
        var wrong = 0;
        foreach (var (name, size) in Files)
        {
            var there = here.TryGetValue(name, out var found);
            if (there && found == size)
                continue;
            if (wrong++ > 0)
                continue;
            words = there
                ? string.Create(CultureInfo.InvariantCulture, $"{SequenceFrames.Shown(name)} is {found} bytes and Patterns' list says {size}")
                : $"{SequenceFrames.Shown(name)} is in Patterns' list and not in the folder";
        }
        return wrong == 0 ? "" : words + (wrong == 1 ? "" : string.Create(CultureInfo.InvariantCulture, $", and {wrong - 1} more")) + " — copy the set again";
    }

    private static PatternsExportList NotUsed(string why) => new() { Unused = $"{FileName} is not used: {why}" };

    /// <summary>The list's words as they pass. Every path is looked at, and only the folder's own are kept.</summary>
    private sealed class Walk(string under, bool ignoreCase)
    {
        private readonly StringComparison _comparison = ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        private readonly HashSet<string> _said = new(StringComparer.Ordinal);
        private readonly HashSet<string> _names = new(ignoreCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        private readonly ImmutableArray<(string, long)>.Builder _files = ImmutableArray.CreateBuilder<(string, long)>();
        private readonly char[] _path = new char[LongestToken];
        private string _at = "";
        private string? _file;
        private bool _inFiles;
        private string? _kind, _as, _rate;
        private int? _version;
        private bool _hasFiles;

        /// <summary>One token; why the list is not used, or null to read on.</summary>
        public string? Take(ref Utf8JsonReader reader)
        {
            var token = reader.TokenType;
            if (reader.CurrentDepth == 0)
                return token is JsonTokenType.StartObject or JsonTokenType.EndObject ? null : NotOurs;
            if (reader.CurrentDepth == 1)
            {
                _inFiles = false;
                if (token == JsonTokenType.PropertyName)
                {
                    _at = Known(ref reader);
                    return _at.Length == 0 || _said.Add(_at) ? null : $"it says \"{_at}\" twice";
                }
                return Fact(ref reader, token);
            }
            return _inFiles && reader.CurrentDepth == 2 ? File(ref reader, token) : null;
        }

        public PatternsExportList Done()
        {
            if (_kind != Kind || _version is null)
                return NotUsed(NotOurs);
            if (_version is < OldestVersion or > NewestVersion)
                return NotUsed(string.Create(CultureInfo.InvariantCulture, $"it is version {_version}, and versions {OldestVersion} to {NewestVersion} are read here"));
            if (_as is not ("sequence" or "still") || _rate is null || !_hasFiles)
                return NotUsed("it does not say what every list does");
            if (_rate.Contains('.', StringComparison.Ordinal) || !SequenceRate.TryRead(_rate, out var rate, out _))
                return NotUsed($"its rate is \"{SequenceFrames.Shown(_rate)}\"");
            if (_files.Count == 0)
                return NotUsed("it does not name these pictures");
            return new PatternsExportList { Rate = _as == "still" ? null : rate, Files = _files.DrainToImmutable() };
        }

        private const string NotOurs = "Patterns did not write it";

        private static string Known(ref Utf8JsonReader reader)
        {
            foreach (var word in (ReadOnlySpan<string>)["kind", "version", "as", "rate", "files"])
            {
                if (reader.ValueTextEquals(word))
                    return word;
            }
            return "";
        }

        private string? Fact(ref Utf8JsonReader reader, JsonTokenType token)
        {
            var text = token == JsonTokenType.String && _at.Length > 0 ? reader.GetString() : null;
            switch (_at)
            {
                case "kind":
                    _kind = text;
                    // Another tool's file is not read to its end for the rest.
                    return _kind == Kind ? null : NotOurs;
                case "version":
                    _version = token == JsonTokenType.Number && reader.TryGetInt32(out var version) ? version : null;
                    return _version is null ? NotOurs : null;
                case "as":
                    _as = text;
                    return null;
                case "rate":
                    _rate = text;
                    return null;
                case "files" when token == JsonTokenType.StartObject:
                    _hasFiles = _inFiles = true;
                    return null;
                default:
                    return null;
            }
        }

        private string? File(ref Utf8JsonReader reader, JsonTokenType token)
        {
            if (token == JsonTokenType.PropertyName)
            {
                if (reader.ValueSpan.Length > LongestToken)
                    return "a path in it is too long";
                var path = _path.AsSpan(0, reader.CopyString(_path));
                if (!Within(path))
                    return "it names a file outside its set";
                _file = path.StartsWith(under, _comparison) && !path[under.Length..].Contains('/') ? path[under.Length..].ToString() : null;
                return _file is null || _names.Add(_file) ? null : $"it names {SequenceFrames.Shown(_file)} twice";
            }
            if (token != JsonTokenType.Number || !reader.TryGetInt64(out var size) || size < 0)
                return "a file in it has no size";
            if (_file is not null)
                _files.Add((_file, size));
            return null;
        }

        /// <summary>Whether a path stays in the list's own folder on every system: names between single slashes, none of them empty, a dot
        /// or two, and no drive, backslash or control character.</summary>
        private static bool Within(ReadOnlySpan<char> path)
        {
            foreach (var part in path.Split('/'))
            {
                if (path[part] is "" or "." or "..")
                    return false;
            }
            foreach (var c in path)
            {
                if (c is '\\' or ':' || char.IsControl(c))
                    return false;
            }
            return true;
        }
    }
}
