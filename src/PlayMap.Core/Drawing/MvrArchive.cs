using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;

namespace PlayMap.Core.Drawing;

/// <summary>An MVR file's archive: a zip whose <c>GeneralSceneDescription.xml</c> and every file it names lie at its root. Nothing in it is
/// ever written under its own name, so a name can only be wrong by leading out of the archive, and one that does refuses the whole of
/// it. An entry in a folder is not used. The stream is the caller's, and stays open for as long as entries are read.</summary>
public sealed class MvrArchive : IDisposable
{
    public const string SceneName = "GeneralSceneDescription.xml";

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static readonly uint[] CrcTable = [.. Enumerable.Range(0, 256).Select(n =>
        Enumerable.Range(0, 8).Aggregate((uint)n, (c, _) => (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1))];

    private readonly ZipArchive _zip;
    private readonly DrawingLimits _limits;
    private readonly ZipArchiveEntry _scene;
    private readonly Dictionary<string, List<ZipArchiveEntry>> _root = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<ZipArchiveEntry> _counted = [];
    private long _unpacked;
    private long _work;

    /// <summary>The drawing's file name, as words carry it.</summary>
    public string Name { get; }

    /// <summary>How many files lie in a folder of the archive, where MVR has none: they are not used.</summary>
    public int InFolders { get; }

    private MvrArchive(ZipArchive zip, string name, DrawingLimits limits)
    {
        (_zip, Name, _limits) = (zip, name, limits);
        foreach (var entry in zip.Entries)
        {
            var steps = entry.FullName.Replace('\\', '/').Split('/');
            if ((steps[0].Length == 0 && steps.Length > 1) || (steps[0].Length > 1 && steps[0][1] == ':') || steps.Contains(".."))
                throw Refused($"names a path outside its folder: '{DrawingWords.Shown(entry.FullName)}' — nothing was read");
            var kept = steps.Where(s => s is not ("" or ".")).ToArray();
            // A folder's own entry holds nothing.
            if (steps[^1].Length == 0 || kept.Length == 0)
                continue;
            if (kept.Length > 1)
                InFolders++;
            else if (_root.TryGetValue(kept[0], out var same))
                same.Add(entry);
            else
                _root[kept[0]] = [entry];
        }
        if (!_root.TryGetValue(SceneName, out var scenes))
            throw new DrawingRefusedException($"{name} is not an MVR file: no {SceneName} at its root");
        if (scenes.Count > 1)
            throw Refused($"holds {scenes.Count.ToString(Inv)} scene files, {Named(scenes)}: which is meant cannot be told");
        _scene = scenes[0];
    }

    private DrawingRefusedException Refused(string words, Exception? inner = null) => new($"{Name} {words}", inner!);

    private static string Named(IEnumerable<ZipArchiveEntry> entries) =>
        string.Join(" and ", entries.Take(3).Select(e => $"'{DrawingWords.Shown(e.FullName)}'"));

    /// <summary>Opens the archive in <paramref name="stream"/>, which must seek. How much its list of entries holds is found out before the
    /// list is built.</summary>
    public static MvrArchive Open(Stream stream, string name, DrawingLimits? limits = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(name);
        limits ??= DrawingLimits.Default;
        name = DrawingWords.Shown(name);
        if (stream.Length > limits.FileBytes)
            throw new DrawingRefusedException(string.Create(Inv, $"{name} is {stream.Length:N0} bytes — a drawing is at most {limits.FileBytes:N0}"));
        try
        {
            HoldEntries(stream, name, limits, ct);
            stream.Position = 0;
            var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
            try
            {
                return new MvrArchive(zip, name, limits);
            }
            catch
            {
                zip.Dispose();
                throw;
            }
        }
        catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException or ArgumentException or NotSupportedException or OverflowException)
        {
            throw new DrawingRefusedException($"{name} is not an MVR file: it is no zip archive, or a damaged one", ex);
        }
    }

    public void Dispose() => _zip.Dispose();

    /// <summary>The scene's XML, without the zeros some programs leave after it.</summary>
    public ReadOnlyMemory<byte> ReadScene(CancellationToken ct = default)
    {
        ReadOnlyMemory<byte> bytes;
        try
        {
            bytes = Unpack(_scene, Math.Min(_limits.SceneBytes, _limits.EntryBytes), ct);
        }
        catch (FormatException ex) when (ex is not DrawingRefusedException)
        {
            // The scene is no piece of the drawing: without it there is none.
            throw new DrawingRefusedException($"{Name}: {ex.Message}", ex);
        }
        var kept = bytes.Span.TrimEnd((byte)0).Length;
        // In UTF-16 with its low byte first, the last letter's own high byte is a nought.
        if (kept % 2 == 1 && kept < bytes.Length && bytes.Span is [0xFF, 0xFE, ..] or [(byte)'<', 0, ..])
            kept++;
        return bytes[..kept];
    }

    /// <summary>A shape's file by the name the scene gives it, unpacked. A name's case may differ from the entry's where only one can be
    /// meant. A file that is not there, or cannot be read, throws <see cref="FormatException"/>: that is the fault of the piece that names
    /// it, and <see cref="DrawingRefusedException"/> the drawing's.</summary>
    public ReadOnlyMemory<byte> Read(string fileName, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        if (!_root.TryGetValue(fileName, out var entries))
            throw new FormatException($"'{DrawingWords.Shown(fileName)}' is not in the archive");
        if (entries.Count > 1)
            throw new FormatException($"'{DrawingWords.Shown(fileName)}' can mean {Named(entries)}: which is meant cannot be told");
        return Unpack(entries[0], _limits.EntryBytes, ct);
    }

    /// <summary>True when a file of this name lies at the archive's root.</summary>
    public bool Has(string fileName) => _root.ContainsKey(fileName);

    private ReadOnlyMemory<byte> Unpack(ZipArchiveEntry entry, long most, CancellationToken ct)
    {
        var shown = DrawingWords.Shown(entry.FullName);
        if (entry.IsEncrypted)
            throw new FormatException($"'{shown}' is encrypted, which MVR does not allow");
        var first = _counted.Add(entry);
        var into = new MemoryStream();
        var crc = ~0u;
        FormatException NotWhatWasPacked() => new($"'{shown}' is damaged: what it unpacks to is not what was packed");
        try
        {
            using var from = entry.Open();
            var piece = new byte[1 << 16];
            int n;
            while ((n = from.Read(piece)) > 0)
            {
                ct.ThrowIfCancellationRequested();
                // Held here to the length its header says: how far the runtime reads a stored entry past it is the runtime's own.
                if (into.Length + n > entry.Length)
                    throw NotWhatWasPacked();
                if (into.Length + n > most)
                    throw Refused(string.Create(Inv, $"holds more than {most:N0} bytes in '{shown}', which is the most taken"));
                if (first && (_unpacked += n) > _limits.AllBytes)
                    throw Refused(string.Create(Inv, $"unpacks to more than {_limits.AllBytes:N0} bytes in all, which is the most taken"));
                if ((_work += n) > _limits.WorkBytes)
                    throw Refused(string.Create(Inv, $"unpacks to more than {_limits.WorkBytes:N0} bytes, a file counted each time it is used, which is the most taken"));
                foreach (var b in piece.AsSpan(0, n))
                    crc = CrcTable[(byte)(crc ^ b)] ^ (crc >> 8);
                into.Write(piece, 0, n);
            }
        }
        catch (Exception ex) when (ex is InvalidDataException or NotSupportedException or EndOfStreamException)
        {
            throw new FormatException($"'{shown}' cannot be unpacked: it is damaged, or packed in a way MVR does not allow", ex);
        }
        // What came out is held to what the entry was made from: one that says it is shorter than it is comes out short.
        if (~crc != entry.Crc32)
            throw NotWhatWasPacked();
        return into.GetBuffer().AsMemory(0, (int)into.Length);
    }

    private const uint EndSignature = 0x06054B50, End64Signature = 0x06064B50, Locator64Signature = 0x07064B50, EntrySignature = 0x02014B50;
    private const int EndBytes = 22, LocatorBytes = 20, End64Bytes = 56, EntryBytes = 46;

    /// <summary>Holds the archive's list of entries to the limits before anything builds it: the count its end record says, and the list
    /// itself, walked a header at a time, since a record can say anything. An archive's end can be told twice, and readers differ in when
    /// they take the second for the first: where both are there and do not tell of one list, no list is the archive's.</summary>
    private static void HoldEntries(Stream stream, string name, DrawingLimits limits, CancellationToken ct)
    {
        DrawingRefusedException TooMany(ulong count) => new(string.Create(Inv, $"{name} holds {count:N0} files — a drawing holds at most {limits.Entries:N0}"));
        var tail = new byte[Math.Min(stream.Length, EndBytes + ushort.MaxValue)];
        var tailAt = stream.Length - tail.Length;
        stream.Position = tailAt;
        stream.ReadExactly(tail);
        var end = tail.Length - EndBytes;
        while (end >= 0 && BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(end)) != EndSignature)
            end--;
        if (end < 0)
            throw new InvalidDataException("no end record");
        ulong disk = BinaryPrimitives.ReadUInt16LittleEndian(tail.AsSpan(end + 4));
        ulong count = BinaryPrimitives.ReadUInt16LittleEndian(tail.AsSpan(end + 10));
        ulong at = BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(end + 16));
        if (end >= LocatorBytes && BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(end - LocatorBytes)) == Locator64Signature)
        {
            var record = new byte[End64Bytes];
            var recordAt = BinaryPrimitives.ReadUInt64LittleEndian(tail.AsSpan(end - LocatorBytes + 8));
            if (recordAt > (ulong)stream.Length)
                throw new InvalidDataException("the end record lies past the end");
            stream.Position = (long)recordAt;
            stream.ReadExactly(record);
            if (BinaryPrimitives.ReadUInt32LittleEndian(record) != End64Signature)
                throw new InvalidDataException("no end record of 64 bits");
            var (count64, at64) = (BinaryPrimitives.ReadUInt64LittleEndian(record.AsSpan(32)), BinaryPrimitives.ReadUInt64LittleEndian(record.AsSpan(48)));
            if ((count != ushort.MaxValue && count != count64) || (at != uint.MaxValue && at != at64))
                throw new InvalidDataException("the two end records tell of two lists");
            (count, at) = (count64, at64);
        }
        else if (disk == ushort.MaxValue)
        {
            throw new InvalidDataException("the end record names another that is not there");
        }
        if (count > (ulong)limits.Entries)
            throw TooMany(count);
        if (at > (ulong)stream.Length)
            throw new InvalidDataException("the list lies past the end");
        var header = new byte[EntryBytes];
        var from = (long)at;
        ulong walked = 0;
        while (from + EntryBytes <= stream.Length)
        {
            ct.ThrowIfCancellationRequested();
            stream.Position = from;
            stream.ReadExactly(header);
            if (BinaryPrimitives.ReadUInt32LittleEndian(header) != EntrySignature)
                break;
            if (++walked > (ulong)limits.Entries)
                throw TooMany(walked);
            from += EntryBytes + BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(28)) + BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(30))
                + BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(32));
            if (from - (long)at > limits.SceneBytes)
                throw new DrawingRefusedException(string.Create(Inv, $"{name} has a list of files longer than {limits.SceneBytes:N0} bytes, which is the most taken"));
        }
        if (walked != count)
            throw new InvalidDataException("the list is not as long as its end record says");
    }
}
