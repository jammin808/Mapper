using PlayMap.Core.Mapping;

namespace PlayMap.Engine.Tests.Optimise;

/// <summary>Folders of numbered pictures made at test time: small grey PNGs, each one level.</summary>
internal static class SequenceClips
{
    public const int Width = 32;
    public const int Height = 18;

    public static void Picture(string path, byte level)
    {
        var samples = new byte[Width * Height];
        Array.Fill(samples, level);
        File.WriteAllBytes(path, PngWriter.Gray8(samples, Width, Height));
    }

    /// <summary>A folder with these pictures in it, each a level of its own by its place.</summary>
    public static string Folder(string parent, string name, params string[] pictures)
    {
        var folder = Directory.CreateDirectory(Path.Combine(parent, name)).FullName;
        for (var i = 0; i < pictures.Length; i++)
            Picture(Path.Combine(folder, pictures[i]), (byte)(40 + i * 200 / Math.Max(1, pictures.Length)));
        return folder;
    }
}
