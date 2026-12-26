using System.Globalization;
using PlayMap.Core.Media;
using PlayMap.Core.Numerics;

namespace PlayMap.Core.Tests.Media;

/// <summary>The one reading of an image sequence's names: which pictures are one run and in which order, what is refused and in which
/// words, and that the answer is the names' alone, never the order a disk lists them in.</summary>
public sealed class SequenceFramesTests
{
    private static string[] Run(string format, int from, int count) =>
        [.. Enumerable.Range(from, count).Select(i => string.Format(CultureInfo.InvariantCulture, format, i))];

    public static TheoryData<string, string[], string?, string[]> Clean() => new()
    {
        { "padded", ["s_00002.png", "s_00000.png", "s_00001.png"], null, ["s_00000.png", "s_00001.png", "s_00002.png"] },
        { "unpadded", ["s_10.png", "s_9.png", "s_8.png"], null, ["s_8.png", "s_9.png", "s_10.png"] },
        // The number is the last run of digits that moves, never simply the last.
        { "a size after it", ["shot_00012_1920x1080.png", "shot_00013_1920x1080.png"], null, ["shot_00012_1920x1080.png", "shot_00013_1920x1080.png"] },
        { "a version after it", ["title_0002_v2.png", "title_0001_v2.png"], null, ["title_0001_v2.png", "title_0002_v2.png"] },
        { "a scale after it", ["frame_0001@2x.png", "frame_0002@2x.png"], null, ["frame_0001@2x.png", "frame_0002@2x.png"] },
        { "digits in the extension", ["a_2.jp2", "a_1.jp2"], null, ["a_1.jp2", "a_2.jp2"] },
        { "one picture", ["shot_0007_v2.png"], null, ["shot_0007_v2.png"] },
        { "one with no number", ["title.png"], null, ["title.png"] },
        { "hidden files", ["._s_00000.png", "s_00000.png", "._s_00001.png", "s_00001.png", ".DS_Store.png"], null, ["s_00000.png", "s_00001.png"] },
        { "files that are no picture", ["s_1.png", "s_2.png", "notes.txt", "patterns-export.json", "s_3"], null, ["s_1.png", "s_2.png"] },
        { "a pattern beside another run", ["s_00001.png", "other_001.png", "s_00000.png", "thumb.png"], "s_%05d.png", ["s_00000.png", "s_00001.png"] },
        { "hashes", ["s_00001.png", "s_00000.png", "s_1.png"], "s_#####.png", ["s_00000.png", "s_00001.png"] },
        { "a pattern says which digits", ["a_01_002.png", "a_01_001.png", "a_02_001.png"], "a_%02d_001.png", ["a_01_001.png", "a_02_001.png"] },
        { "a pattern and hidden files", ["._s_1.png", "s_1.png"], "s_%d.png", ["s_1.png"] },
        { "eighteen digits", ["s_999999999999999998.png", "s_999999999999999999.png"], null, ["s_999999999999999998.png", "s_999999999999999999.png"] },
    };

    [Theory]
    [MemberData(nameof(Clean))]
    public void OneRunIsReadInTheOrderOfItsNumbers(string what, string[] names, string? pattern, string[] frames)
    {
        var read = SequenceFrames.Read(names, pattern);
        Assert.True(!read.Refused, $"{what}: {read.Problem}");
        Assert.Equal(frames, read.Frames);
        Assert.Equal((0L, "", ""), (read.Missing, read.FirstMissing, read.Gap));
    }

    public static TheoryData<string, string[], string?, string> Refused() => new()
    {
        { "two runs", [.. Run("s_{0:D5}.png", 0, 120), .. Run("other_{0:D3}.png", 1, 2)], null, "two sequences here: other_%03d.png (2) and s_%05d.png (120) — import one by its pattern" },
        { "a stray picture", [.. Run("s_{0:D5}.png", 0, 12), "thumb.png"], null, "two sequences here: s_%05d.png (12) and thumb.png (1) — import one by its pattern" },
        { "three runs", ["a_1.png", "a_2.png", "b_1.png", "c_1.png", "c_2.png", "c_3.png"], null, "3 sequences here: a_%d.png (2), b_%d.png (1) and 1 more — import one by its pattern" },
        { "one name, two extensions", ["s_1.png", "s_2.png", "s_1.jpg"], null, "two sequences here: s_%d.jpg (1) and s_%d.png (2) — import one by its pattern" },
        { "a clock", ["01_02.png", "01_03.png", "02_02.png"], null, "two sequences here: 01_%02d.png (2) and 02_%02d.png (1) — import one by its pattern" },
        { "a mark no pattern can write", ["VT #2_1.png", "VT #2_2.png", "x_1.png"], null, "two sequences here: VT #2_%d.png (2) and x_%d.png (1) — give each a folder of its own" },
        { "one number twice", ["s_1.png", "s_01.png", "s_2.png"], null, "two pictures have the same number: s_01.png and s_1.png" },
        { "one number twice by a pattern", ["s_2.png", "s_1.png", "s_01.png"], "s_%d.png", "two pictures have the same number: s_01.png and s_1.png" },
        { "no numbers", ["b.png", "a.png"], null, "these pictures have no numbers: a.png and b.png" },
        { "no numbers, many", ["b.png", "a.png", "c.png"], null, "these pictures have no numbers: a.png and 2 more" },
        { "nothing", [], null, "no pictures" },
        { "no picture", ["readme.txt", ".hidden_1.png"], null, "no pictures" },
        { "a pattern nothing matches", ["s_1.png"], "t_%d.png", "no pictures match t_%d.png" },
        { "a pattern too wide", ["s_1.png"], "s_%99999999999999999999d.png", "no pictures match s_%99999999999999999999d.png" },
        { "no pattern", ["s_1.png"], "s_1.png", "s_1.png has no number: write it s_%05d.png or s_#####.png" },
        { "nineteen digits", ["s_1000000000000000000.png", "s_1000000000000000001.png"], null, "s_1000000000000000000.png: its number is too long to be one" },
    };

    [Theory]
    [MemberData(nameof(Refused))]
    public void WhatIsNoSingleRunIsRefusedInWords(string what, string[] names, string? pattern, string words)
    {
        var read = SequenceFrames.Read(names, pattern);
        Assert.True(read.Refused, what);
        Assert.Equal(words, read.Problem);
        Assert.Empty(read.Frames);
    }

    [Fact]
    public void AGapIsCountedAndTheFirstNumberLeftOutIsNamed()
    {
        var names = Run("s_{0:D6}.png", 118, 12).Where(n => n is not ("s_000121.png" or "s_000122.png" or "s_000127.png"));
        var read = SequenceFrames.Read(names);
        Assert.False(read.Refused, read.Problem);
        Assert.Equal(9, read.Frames.Length);
        Assert.Equal((3L, "000121"), (read.Missing, read.FirstMissing));
        Assert.Equal("3 pictures missing, first 000121", read.Gap);
        Assert.Equal(("000118", "000129"), (read.First, read.Last));
        Assert.Equal("1 picture missing, first 2", SequenceFrames.Read(["a_1.png", "a_3.png"]).Gap);
    }

    [Fact]
    public void TheDisksOrderDoesNotReachTheAnswer()
    {
        var random = new Pcg32(7);
        foreach (var (names, pattern) in Clean().Select(r => ((string[])r[1], (string?)r[2])).Concat(Refused().Select(r => ((string[])r[1], (string?)r[2]))))
        {
            var once = SequenceFrames.Read(names, pattern);
            for (var turn = 0; turn < 20; turn++)
            {
                var other = (string[])names.Clone();
                for (var i = other.Length - 1; i > 0; i--)
                {
                    var j = (int)(random.NextUInt() % (uint)(i + 1));
                    (other[i], other[j]) = (other[j], other[i]);
                }
                var again = SequenceFrames.Read(other, pattern);
                Assert.Equal(once.Problem, again.Problem);
                Assert.Equal(once.Frames.ToArray(), again.Frames.ToArray());
                Assert.Equal(once.Gap, again.Gap);
            }
        }
    }

    /// <summary>Hostile names are read as text: nothing in one is a rule, a line or a direction, and at most two are ever said.</summary>
    [Fact]
    public void AHostileNameIsShownAsPlainTextAndCut()
    {
        var turned = "\u202Egnp.exe\"\n%d";
        var words = SequenceFrames.Read([turned + ".png", new string('x', 250) + "1.png", new string('x', 250) + "2.png"]).Problem;
        Assert.DoesNotContain(words, c => char.IsControl(c) || c == '\u202E');
        Assert.InRange(words.Length, 40, 300);
        Assert.Contains("(2)", words, StringComparison.Ordinal);
        Assert.Equal(("s_", 1, "_%d#.png"), SequenceFrames.Placeholder("s_%d_%d#.png"));
        Assert.Equal(("100% ", 3, ".png"), SequenceFrames.Placeholder("100% ###.png"));
        Assert.Null(SequenceFrames.Placeholder("100%.png"));
        Assert.Null(SequenceFrames.Placeholder("%0"));
    }

    [Fact]
    public void ManyNamesAreReadInStepsThatGrowWithThem()
    {
        const int count = 20_000;
        foreach (var names in new[]
        {
            Run("s_{0:D5}.png", 0, count),
            Run("n{0}_v2.png", 0, count),
            // Every name a run of its own: the worst a folder can be.
            [.. Enumerable.Range(0, count).Select(i => string.Create(CultureInfo.InvariantCulture, $"{(char)('a' + i % 26)}{new string('q', i / 26 % 200)}{(char)('a' + i / 5200)}{i}.png"))],
        })
        {
            var read = SequenceFrames.Read(names);
            Assert.InRange(read.Steps, count, count * 40L);
        }
        var clean = SequenceFrames.Read(Run("s_{0:D5}.png", 0, count));
        Assert.Equal(count, clean.Frames.Length);
        Assert.Equal("s_19999.png", clean.Frames[^1]);
    }
}
