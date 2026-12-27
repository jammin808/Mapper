using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace PlayMap.Core.Tests.Drawing;

/// <summary>An entry as the test writer writes it: its bytes, and what it says of them where that is not the truth.</summary>
internal sealed record ZipBytes(string Name, byte[] Data)
{
    public bool Stored { get; init; }
    public uint? SaysLength { get; init; }
    public bool Encrypted { get; init; }
    public ushort? SaysMethod { get; init; }

    /// <summary>A byte of the packed data turned over after the check was worked out.</summary>
    public bool Damaged { get; init; }

    public ZipBytes(string name, string text)
        : this(name, Encoding.UTF8.GetBytes(text))
    {
    }
}

/// <summary>Drawings in bytes: a zip written by hand, so that it can say what is not so.</summary>
internal static class DrawingBytes
{
    public const string SceneName = "GeneralSceneDescription.xml";

    public static byte[] Zip(IEnumerable<ZipBytes> entries, ulong? saysCount = null)
    {
        using var file = new MemoryStream();
        using var list = new MemoryStream();
        using var w = new BinaryWriter(file, Encoding.UTF8, leaveOpen: true);
        using var l = new BinaryWriter(list, Encoding.UTF8, leaveOpen: true);
        var count = 0;
        foreach (var e in entries)
        {
            var name = Encoding.UTF8.GetBytes(e.Name);
            var packed = e.Stored ? e.Data.ToArray() : Deflate(e.Data);
            var crc = Crc(e.Data);
            if (e.Damaged)
                packed[^1] ^= 0x55;
            var flags = (ushort)(0x0800 | (e.Encrypted ? 1 : 0));
            var method = e.SaysMethod ?? (ushort)(e.Stored ? 0 : 8);
            var length = e.SaysLength ?? (uint)e.Data.Length;
            var at = (uint)file.Position;
            w.Write(0x04034B50u);
            foreach (var into in new[] { w, l })
            {
                if (into == l)
                {
                    l.Write(0x02014B50u);
                    l.Write((ushort)20);
                }
                into.Write((ushort)20);
                into.Write(flags);
                into.Write(method);
                into.Write(0u);
                into.Write(crc);
                into.Write((uint)packed.Length);
                into.Write(length);
                into.Write((ushort)name.Length);
                into.Write((ushort)0);
            }
            w.Write(name);
            w.Write(packed);
            l.Write((ushort)0);
            l.Write((ushort)0);
            l.Write((ushort)0);
            l.Write(0u);
            l.Write(at);
            l.Write(name);
            count++;
        }
        var from = (uint)file.Position;
        w.Write(list.ToArray());
        var says = saysCount ?? (ulong)count;
        if (says >= ushort.MaxValue)
        {
            var record = (ulong)file.Position;
            w.Write(0x06064B50u);
            w.Write(44UL);
            w.Write((ushort)45);
            w.Write((ushort)45);
            w.Write(0UL);
            w.Write(says);
            w.Write(says);
            w.Write((ulong)list.Length);
            w.Write((ulong)from);
            w.Write(0x07064B50u);
            w.Write(0u);
            w.Write(record);
            w.Write(1u);
        }
        w.Write(0x06054B50u);
        w.Write(0u);
        w.Write((ushort)Math.Min(says, ushort.MaxValue));
        w.Write((ushort)Math.Min(says, ushort.MaxValue));
        w.Write((uint)list.Length);
        w.Write(from);
        w.Write((ushort)0);
        return file.ToArray();
    }

    public static byte[] Zip(params ZipBytes[] entries) => Zip(entries.AsEnumerable());

    /// <summary>The entries' archive with its end told twice: the later record, of 64 bits, tells of all of them, and the end record of a list
    /// of its own that holds the first <paramref name="told"/>, but for each number it leaves to the other.</summary>
    public static byte[] TwoEnds(ZipBytes[] entries, int told, bool disk, bool count, bool at)
    {
        var whole = Zip(entries);
        var (listAt, few) = (BitConverter.ToUInt32(whole, whole.Length - 6), Zip(entries[..told]));
        var fewAt = BitConverter.ToUInt32(few, few.Length - 6);
        using var file = new MemoryStream();
        using var w = new BinaryWriter(file, Encoding.UTF8, leaveOpen: true);
        w.Write(whole.AsSpan(0, whole.Length - 22));
        w.Write(0u);
        var from = (uint)file.Position;
        w.Write(few.AsSpan((int)fewAt, few.Length - 22 - (int)fewAt));
        w.Write(0u);
        var record = (ulong)file.Position;
        w.Write(0x06064B50u);
        w.Write(44UL);
        w.Write((ushort)45);
        w.Write((ushort)45);
        w.Write(0UL);
        w.Write((ulong)entries.Length);
        w.Write((ulong)entries.Length);
        w.Write((ulong)(whole.Length - 22 - listAt));
        w.Write((ulong)listAt);
        w.Write(0x07064B50u);
        w.Write(0u);
        w.Write(record);
        w.Write(1u);
        w.Write(0x06054B50u);
        w.Write(disk ? ushort.MaxValue : (ushort)0);
        w.Write(disk ? ushort.MaxValue : (ushort)0);
        w.Write(count ? ushort.MaxValue : (ushort)told);
        w.Write(count ? ushort.MaxValue : (ushort)told);
        w.Write((uint)(few.Length - 22 - fewAt));
        w.Write(at ? uint.MaxValue : told == entries.Length ? listAt : from);
        w.Write((ushort)0);
        return file.ToArray();
    }

    /// <summary>A whole drawing: the scene's children of Scene, and the files beside it.</summary>
    public static string Scene(string body) =>
        $"""<?xml version="1.0" encoding="UTF-8"?><GeneralSceneDescription verMajor="1" verMinor="6" provider="Test"><Scene>{body}</Scene></GeneralSceneDescription>""";

    /// <summary>One layer with these children.</summary>
    public static string Layer(string children) =>
        Scene($"""<Layers><Layer name="Stage" uuid="11111111-0000-4000-8000-000000000001"><ChildList>{children}</ChildList></Layer></Layers>""");

    /// <summary>A UUID that ends in a number.</summary>
    public static string Id(int n) => $"22222222-0000-4000-8000-{n:x12}";

    private static byte[] Deflate(byte[] data)
    {
        using var into = new MemoryStream();
        using (var deflate = new DeflateStream(into, CompressionLevel.Fastest, leaveOpen: true))
            deflate.Write(data);
        return into.ToArray();
    }

    /// <summary>CRC-32 as zip has it, a bit at a time.</summary>
    private static uint Crc(ReadOnlySpan<byte> data)
    {
        var crc = ~0u;
        foreach (var b in data)
        {
            crc ^= b;
            for (var k = 0; k < 8; k++)
                crc = (crc & 1) != 0 ? 0xEDB88320 ^ (crc >> 1) : crc >> 1;
        }
        return ~crc;
    }
}
