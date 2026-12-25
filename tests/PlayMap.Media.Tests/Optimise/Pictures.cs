using System.Buffers.Binary;
using System.IO.Compression;
using PlayMap.Core.Mapping;
using PlayMap.Core.Media.Hap;
using PlayMap.Core.Time;
using PlayMap.Media.Optimise;

namespace PlayMap.Media.Tests.Optimise;

/// <summary>Folders of numbered pictures made sample by sample, each removed with this.</summary>
internal sealed class Pictures : IDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("playmap-sequence-");

    public Pictures() => TestMedia.Ensure();

    public string Root => _dir.FullName;

    public void Dispose() => _dir.Delete(recursive: true);

    /// <summary>A PNG of <paramref name="channels"/> (1 grey, 3 colour, 4 colour and alpha) at 8 or 16 bits, rows tight.</summary>
    public static byte[] Png(int width, int height, int channels, ReadOnlySpan<byte> samples, int depth = 8)
    {
        var row = width * channels * depth / 8;
        var rows = new byte[height * (row + 1)];
        for (var y = 0; y < height; y++)
            samples.Slice(y * row, row).CopyTo(rows.AsSpan(y * (row + 1) + 1));
        using var file = new MemoryStream();
        file.Write([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]);
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = (byte)depth;
        header[9] = channels switch { 1 => 0, 3 => 2, _ => 6 };
        Chunk("IHDR"u8, header);
        using var packed = new MemoryStream();
        using (var z = new ZLibStream(packed, CompressionLevel.Fastest, true))
            z.Write(rows);
        Chunk("IDAT"u8, packed.ToArray());
        Chunk("IEND"u8, []);
        return file.ToArray();

        void Chunk(ReadOnlySpan<byte> type, byte[] data)
        {
            Span<byte> number = stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
            file.Write(number);
            file.Write(type);
            file.Write(data);
            BinaryPrimitives.WriteUInt32BigEndian(number, PngWriter.Crc32(PngWriter.Crc32(0xFFFFFFFFu, type), data) ^ 0xFFFFFFFFu);
            file.Write(number);
        }
    }

    /// <summary>A folder of <paramref name="count"/> files, <c>titles_00000.png</c> and on.</summary>
    public string Folder(int count, Func<int, byte[]> file, string ending = "png")
    {
        var folder = Directory.CreateDirectory(Path.Combine(Root, Guid.NewGuid().ToString("N"))).FullName;
        for (var i = 0; i < count; i++)
            File.WriteAllBytes(At(folder, i, ending), file(i));
        return folder;
    }

    public static string At(string folder, int index, string ending = "png") => Path.Combine(folder, $"titles_{index:00000}.{ending}");

    /// <summary>What a worker is asked for the pictures as they are now.</summary>
    public async Task<SequenceTranscodeRequest> Ask(string folder, HapCodec codec, FrameRate? rate = null)
    {
        var files = ImageSequence.Resolve(folder);
        var (hash, size) = await new ContentHasher().HashSequenceAsync(folder, files);
        return new SequenceTranscodeRequest(folder, Path.Combine(Root, Guid.NewGuid().ToString("N") + ".mov"), codec, rate ?? FrameRate.Fps50, files.Count, size, hash);
    }

    /// <summary>A title of one colour with a soft edge of its own alpha and clear black round it, moved a little by its number.</summary>
    public static byte[] Title(int width, int height, int index, byte most = 255)
    {
        var rgba = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var inside = Math.Min(Math.Min(x - 9 - index % 5, width - 10 - x), Math.Min(y - 7, height - 8 - y));
                var alpha = Math.Clamp(inside * 51, 0, 255) * most / 255;
                if (alpha > 0)
                    (rgba[(y * width + x) * 4], rgba[(y * width + x) * 4 + 1], rgba[(y * width + x) * 4 + 2], rgba[(y * width + x) * 4 + 3]) = (240, 200, 40, (byte)alpha);
            }
        }
        return rgba;
    }
}
