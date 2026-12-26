using System.Globalization;
using System.Text;
using PlayMap.Core.Media;
using PlayMap.Core.Time;

namespace PlayMap.Core.Tests.Media;

/// <summary>The list Patterns writes beside a set, read for one folder of it: what it gives, and every way it can be no list to go by,
/// each with its words. A path in it is only ever text.</summary>
public sealed class PatternsExportListTests
{
    private const string Folder = "p0001/1920x1080";
    private const string Two = """ "p0001/1920x1080/a_00000.png": 10, "p0001/1920x1080/a_00001.png": 20 """;

    private static string List(string files = Two, string head = """ "kind": "patterns lower thirds", "version": 1, "as": "sequence", "rate": "50" """) =>
        "{" + head + """, "frames": 2, "firstHoldFrame": null, "sizes": ["1920x1080"], "people": ["p0001"], "notes": [], "files": {""" + files + "}}\n";

    private static readonly (string Name, long Size)[] Both = [("a_00000.png", 10), ("a_00001.png", 20)];

    private static Dictionary<string, long> Here(params (string Name, long Size)[] files) => files.ToDictionary(f => f.Name, f => f.Size, StringComparer.Ordinal);

    private static PatternsExportList Read(string json, string folder = Folder, Dictionary<string, long>? here = null)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
        return PatternsExportList.Read(stream, folder, here ?? Here(Both));
    }

    [Fact]
    public void ItGivesTheRateAndLooksAtTheFoldersOwnPictures()
    {
        var list = Read(List(""" "people.csv": 5, "p0001/960x540/a_00000.png": 1, "p0002/1920x1080/a_00000.png": 2, "p0001/1920x1080/deep/b_00000.png": 3,""" + Two));
        Assert.Equal(("", (FrameRate?)FrameRate.Fps50, 2L, ""), (list.Unused, list.Rate, list.Named, list.Lacks));
        var own = Read(List(""" "a_00000.png": 1, "p0001/a_00000.png": 2 """), "", Here(("a_00000.png", 1)));
        Assert.Equal((1L, ""), (own.Named, own.Lacks));
        Assert.Equal(new FrameRate(30000, 1001), Read(List().Replace("\"50\"", "\"30000/1001\"", StringComparison.Ordinal)).Rate);
        // One picture is no sequence's rate.
        var still = Read(List().Replace("\"sequence\"", "\"still\"", StringComparison.Ordinal));
        Assert.Equal(("", (FrameRate?)null, 2L), (still.Unused, still.Rate, still.Named));
        // The disk's own rule for names is the list's.
        Assert.Contains("does not name these pictures", Read(List(), "P0001/1920X1080").Unused, StringComparison.Ordinal);
        var windows = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase) { ["A_00000.PNG"] = 10, ["a_00001.png"] = 20 };
        var alike = Read(List(), "P0001/1920X1080", windows);
        Assert.Equal((2L, ""), (alike.Named, alike.Lacks));
        Assert.Contains("it names A_00000.PNG twice", Read(List(Two + """, "p0001/1920x1080/a_00000.PNG": 10 """), Folder, windows).Unused, StringComparison.Ordinal);
    }

    [Fact]
    public void WhatTheFolderLacksIsNamed()
    {
        const string again = " — copy the set again, then import it again";
        string Lacks(params (string Name, long Size)[] files) => Read(List(), Folder, Here(files)).Lacks;
        Assert.Equal("", Lacks(("a_00000.png", 10), ("a_00001.png", 20), ("notes.txt", 3)));
        Assert.Equal("a_00001.png is in Patterns' list and not in the folder" + again, Lacks(("a_00000.png", 10)));
        Assert.Equal("a_00000.png is 9 bytes and Patterns' list says 10" + again, Lacks(("a_00000.png", 9), ("a_00001.png", 20)));
        Assert.Equal("a_00000.png is in Patterns' list and not in the folder, and 1 more" + again, Lacks());
    }

    /// <summary>What reading costs grows with the folder and not with the list: a list of any length beside one picture is read in the memory
    /// a short one takes, however many names it has that the folder has not.</summary>
    [Fact]
    public void NamesThatAreNotInTheFolderAreCountedAndNotKept()
    {
        static (long Bytes, PatternsExportList List) Cost(int absent)
        {
            var text = Encoding.UTF8.GetBytes(List(string.Join(",", Enumerable.Range(0, absent).Select(i => string.Create(CultureInfo.InvariantCulture, $"\"p0001/1920x1080/b_{i:D7}.png\": 1")))
                + """, "p0001/1920x1080/a_00000.png": 10 """));
            var here = Here(("a_00000.png", 10));
            using var stream = new MemoryStream(text);
            var before = GC.GetAllocatedBytesForCurrentThread();
            var list = PatternsExportList.Read(stream, Folder, here);
            return (GC.GetAllocatedBytesForCurrentThread() - before, list);
        }
        Cost(10);
        var few = Cost(10);
        var many = Cost(200_000);
        Assert.Equal("b_0000000.png is in Patterns' list and not in the folder, and 199999 more — copy the set again, then import it again", many.List.Lacks);
        Assert.Equal((11L, 200_001L), (few.List.Named, many.List.Named));
        Assert.InRange(many.Bytes, 0, few.Bytes + 100_000);
    }

    /// <summary>Version 2 says more: fields at every level, some named like the ones read here, the files in another order and before the
    /// rest, and a person's folder named by a sheet's id. The rate, the pictures and what a folder lacks are version 1's.</summary>
    [Fact]
    public void TheNextVersionSaysTheSameAmongMore()
    {
        const string json = """
            {
              "files": { "id-1042/1920x1080/a_00001.png": 20, "people.csv": 5, "id-1042/1920x1080/a_00000.png": 10 },
              "parts": { "files": { "../x": "no size" }, "rate": 25, "frames": [ { "version": 9, "kind": "another tool" } ] },
              "people": [ { "folder": "id-1042", "as": "still", "files": { "id-1042/1920x1080/a_00000.png": 11 } } ],
              "outputs": { "id-1042/1920x1080": { "sha256": "00", "deep": { "deeper": [ [ 1, { "rate": "1" } ] ] } } },
              "rate": "50", "peopleCsv": null, "as": "sequence", "version": 2, "stamped": true, "kind": "patterns lower thirds"
            }
            """;
        foreach (var here in new[] { Here(Both), Here(("a_00000.png", 9), ("a_00001.png", 20)), Here(("a_00001.png", 20)) })
            Assert.Equal(Read(List(), Folder, here), Read(json, "id-1042/1920x1080", here));
        Assert.Equal(("", (FrameRate?)FrameRate.Fps50, 2L), (Read(json, "id-1042/1920x1080").Unused, Read(json, "id-1042/1920x1080").Rate, Read(json, "id-1042/1920x1080").Named));
    }

    public static TheoryData<string, string> NoListToGoBy()
    {
        var c = List();
        string With(string from, string to) => c.Replace(from, to, StringComparison.Ordinal);
        return new TheoryData<string, string>
        {
            { "", "it cannot be read" },
            { "pictures", "it cannot be read" },
            { "[1, 2]", "Patterns did not write it" },
            { "{}", "Patterns did not write it" },
            { c[..(c.Length / 2)], "it cannot be read" },
            { c + "{}", "it cannot be read" },
            { With("patterns lower thirds", "another tool"), "Patterns did not write it" },
            { With("\"version\": 1", "\"version\": 3"), "it is version 3, and versions 1 to 2 are read here" },
            { With("\"version\": 1", "\"version\": 0"), "it is version 0, and versions 1 to 2 are read here" },
            { With("\"version\": 1", "\"version\": \"1\""), "Patterns did not write it" },
            { With("\"version\": 1,", ""), "Patterns did not write it" },
            { With("\"rate\"", "\"rates\""), "it does not say what every list does" },
            { With("\"sequence\"", "\"film\""), "it does not say what every list does" },
            { With("\"files\": {", "\"file\": {"), "it does not say what every list does" },
            { With("\"50\"", "\"fast\""), "its rate is \"fast\"" },
            { With("\"50\"", "\"29.97\""), "its rate is \"29.97\"" },
            { With("\"50\"", "\"50/0\""), "its rate is \"50/0\"" },
            { With("\"50\"", "\"500\""), "its rate is \"500\"" },
            { With("\"rate\"", "\"rate\": \"25\", \"rate\""), "it says \"rate\" twice" },
            { With("a_00001.png", "a_00000.png"), "it names a_00000.png twice" },
            { With("p0001/1920x1080/a_00001.png", "../a_00001.png"), "it names a file outside its set" },
            { With("p0001/1920x1080/a_00001.png", "p0001/1920x1080/../../../a.png"), "it names a file outside its set" },
            { With("p0001/1920x1080/a_00001.png", "/etc/hosts"), "it names a file outside its set" },
            { With("p0001/1920x1080/a_00001.png", "C:/a.png"), "it names a file outside its set" },
            { With("p0001/1920x1080/a_00001.png", @"p0001\\1920x1080\\a.png"), "it names a file outside its set" },
            { With("p0001/1920x1080/a_00001.png", ""), "it names a file outside its set" },
            { With(": 20", ": -1"), "a file in it has no size" },
            { With(": 20", ": \"20\""), "a file in it has no size" },
            { With(": 20", ": {\"size\": 20}"), "a file in it has no size" },
            { With("p0001/", "p0009/"), "it does not name these pictures" },
            { With("a_00001.png", new string('a', 20_000)), "a path in it is too long" },
            { With("a_00001.png", new string('a', 200_000)), "a word in it is too long" },
        };
    }

    [Theory]
    [MemberData(nameof(NoListToGoBy))]
    public void AnythingElseIsNotUsedAndSaysWhy(string json, string why)
    {
        var list = Read(json);
        Assert.Equal((PatternsExportList.FileName + " is not used: " + why, (FrameRate?)null, 0L, ""), (list.Unused, list.Rate, list.Named, list.Lacks));
    }

    [Fact]
    public void ALongerFileThanPatternsWritesIsNotReadOn()
    {
        using (var most = new Padded(List(), PatternsExportList.MostBytes))
            Assert.Equal("", PatternsExportList.Read(most, Folder, Here(Both)).Unused);
        using var more = new Padded(List(), PatternsExportList.MostBytes + 1);
        Assert.Contains("larger than 256 MB", PatternsExportList.Read(more, Folder, Here(Both)).Unused, StringComparison.Ordinal);
    }

    /// <summary>The bytes come as the disk gives them, and a list is the same one however they are cut.</summary>
    [Fact]
    public void AListReadAByteAtATimeIsTheSame()
    {
        var files = string.Join(",", Enumerable.Range(0, 3000).Select(i => string.Create(CultureInfo.InvariantCulture, $"\"p0001/1920x1080/å_{i:D5}.png\": {i}")));
        using var stream = new Dripping(Encoding.UTF8.GetBytes(List(files)));
        var here = Enumerable.Range(0, 3000).ToDictionary(i => string.Create(CultureInfo.InvariantCulture, $"å_{i:D5}.png"), i => (long)i, StringComparer.Ordinal);
        here["å_02999.png"] = 1;
        var list = PatternsExportList.Read(stream, Folder, here);
        Assert.Equal(("", 3000L, "å_02999.png is 1 bytes and Patterns' list says 2999 — copy the set again, then import it again"), (list.Unused, list.Named, list.Lacks));
    }

    /// <summary>A list, and then spaces to a length.</summary>
    private sealed class Padded(string text, long length) : Bytes(length)
    {
        private readonly byte[] _text = Encoding.UTF8.GetBytes(text);

        protected override int Fill(Span<byte> buffer, long at)
        {
            buffer.Fill((byte)' ');
            if (at < _text.Length)
                _text.AsSpan((int)at, (int)Math.Min(buffer.Length, _text.Length - at)).CopyTo(buffer);
            return buffer.Length;
        }
    }

    private sealed class Dripping(byte[] text) : Bytes(text.Length)
    {
        protected override int Fill(Span<byte> buffer, long at)
        {
            buffer[0] = text[at];
            return 1;
        }
    }

    private abstract class Bytes(long length) : Stream
    {
        private long _at;

        protected abstract int Fill(Span<byte> buffer, long at);

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            var left = length - _at;
            if (left <= 0 || buffer.Length == 0)
                return 0;
            var read = Fill(buffer[..(int)Math.Min(left, buffer.Length)], _at);
            _at += read;
            return read;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => length;
        public override long Position { get => _at; set => throw new NotSupportedException(); }
        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
