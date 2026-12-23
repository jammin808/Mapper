using System.Globalization;
using PlayMap.Core.Mapping;
using PlayMap.Core.Time;

namespace PlayMap.Core.Content;

/// <summary>A clip of the frame code as numbered 8-bit grey pictures: picture n is show frame n at the clip's own rate, from output 0 and
/// no node, so a player that shows it is read as the machine under test and never as one of the show's outputs.</summary>
public static class FrameCodeSequence
{
    /// <summary>The most pictures of one sequence, and the most pixels of one picture.</summary>
    public const int MaxFrames = 100_000;
    public const long MaxPixels = 1L << 26;

    /// <summary>Why a sequence cannot be made, in words; "" when it can.</summary>
    public static string Refusal(int width, int height, FrameRate rate, int frames)
    {
        if (width < 1 || height < 1 || width > FrameCodeReader.MaxSide || height > FrameCodeReader.MaxSide || (long)width * height > MaxPixels)
            return string.Create(CultureInfo.InvariantCulture, $"{width} x {height} is no picture this makes: {FrameCodeReader.MaxSide} a side and {MaxPixels} pixels are the most");
        if (FrameCode.Refusal(width, height, 0) is { Length: > 0 } why)
            return why;
        if (!rate.IsValid)
            return "the rate is not one: give 25, 59.94 or 60000/1001";
        return frames is < 1 or > MaxFrames ? string.Create(CultureInfo.InvariantCulture, $"{frames} frames: 1 to {MaxFrames} are made") : "";
    }

    /// <summary>Picture <paramref name="frame"/> in 8-bit grey, rows tight.</summary>
    public static byte[] Picture(int width, int height, FrameRate rate, int frame)
    {
        var grey = new byte[width * height];
        FrameCode.Paint(grey, width, height, FrameCode.At(frame / rate.Value, rate.Value, 0, 0));
        return grey;
    }

    /// <summary>A picture's file name: its number in six digits, from 0.</summary>
    public static string FileName(int frame) => string.Create(CultureInfo.InvariantCulture, $"frame_{frame:000000}.png");

    /// <summary>Writes the sequence into a folder it makes, or one that holds nothing: pictures of another sequence among these would read as
    /// this one's faults.</summary>
    public static void Write(string folder, int width, int height, FrameRate rate, int frames)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        if (Refusal(width, height, rate, frames) is { Length: > 0 } why)
            throw new ArgumentException(why, nameof(frames));
        Directory.CreateDirectory(folder);
        if (Directory.EnumerateFileSystemEntries(folder).Any())
            throw new IOException($"{folder} is not empty: give a new folder");
        for (var i = 0; i < frames; i++)
            File.WriteAllBytes(Path.Combine(folder, FileName(i)), PngWriter.Gray8(Picture(width, height, rate, i), width, height));
    }
}
