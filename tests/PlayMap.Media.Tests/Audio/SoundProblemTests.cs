using System.Buffers.Binary;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using PlayMap.Media.Audio;

namespace PlayMap.Media.Tests.Audio;

/// <summary>What a decoder says of a sound that stopped before its end: a file cut short and a read that failed are told apart from an end, and a
/// whole file is never spoken of.</summary>
public sealed class SoundProblemTests : IDisposable
{
    private const int Rate = FfmpegAudioDecoder.SampleRate;
    private const long Second = 1_000_000_000;

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("playmap-soundproblem-");

    public void Dispose() => _folder.Delete(recursive: true);

    private string At(string name) => Path.Combine(_folder.FullName, name);

    private string Make(string name, params string[] how)
    {
        TestMedia.Ensure();
        TestMedia.Run([.. how, At(name)]);
        return At(name);
    }

    private static string[] Tone(double seconds) => ["-f", "lavfi", "-i", string.Create(CultureInfo.InvariantCulture, $"sine=440:r=48000:d={seconds}")];

    private static readonly string[] Picture = ["-f", "lavfi", "-i", "testsrc2=s=64x64:r=25:d=6"];

    /// <summary>Six tenths of a file, as a copy that stopped leaves it.</summary>
    private string Cut(string whole)
    {
        var bytes = File.ReadAllBytes(whole);
        var cut = At("cut" + Path.GetExtension(whole));
        File.WriteAllBytes(cut, bytes[..(bytes.Length * 6 / 10)]);
        return cut;
    }

    private static long Rest(FfmpegAudioDecoder decoder)
    {
        long all = 0, some;
        while ((some = decoder.Skip(Rate)) > 0)
            all += some;
        return all;
    }

    /// <summary>A file cut short is said, with the place it breaks off and no folder, at its end and not before; the seeks an output makes after a
    /// clock that runs on leave the words as they are; a place that is heard again takes them back.</summary>
    [Theory]
    [InlineData("film.mp4")]
    [InlineData("sound.m4a")]
    [InlineData("sound.flac")]
    [InlineData("sound.mp3")]
    public void ACutFileIsSaid(string name)
    {
        var whole = name switch
        {
            "film.mp4" => Make(name, [.. Picture, .. Tone(6), "-c:v", "mpeg4", "-c:a", "aac", "-movflags", "+faststart"]),
            "sound.m4a" => Make(name, [.. Tone(6), "-c:a", "aac", "-movflags", "+faststart"]),
            _ => Make(name, Tone(6)),
        };
        using var decoder = new FfmpegAudioDecoder(Cut(whole));
        Assert.Equal(Rate, decoder.Skip(Rate));
        Assert.Equal("", decoder.Problem);
        var heard = Rate + Rest(decoder);
        Assert.InRange(heard, 2 * Rate, 5 * Rate);
        var said = decoder.Problem;
        Assert.Matches($"^cut\\{Path.GetExtension(name)}'s sound ends at 0:0{heard / Rate}, but the file says 0:0[56]: it may be cut short, copy it again$", said);
        for (var at = 5 * Second; at < 5 * Second + Second / 2; at += Second / 10)
        {
            decoder.Seek(at);
            Assert.Equal(0, decoder.Skip(480));
            Assert.Same(said, decoder.Problem);
        }
        decoder.Seek(Second);
        Assert.Equal(480, decoder.Skip(480));
        Assert.Equal("", decoder.Problem);
        Rest(decoder);
        Assert.Equal(said, decoder.Problem);
    }

    /// <summary>A file whose times begin late is said to be cut where it is: a MOV's length is counted from its own beginning.</summary>
    [Theory]
    [InlineData("late.mp4")]
    [InlineData("late.m4a")]
    public void ACutFileWhoseTimesBeginLateIsSaid(string name)
    {
        using var decoder = new FfmpegAudioDecoder(Cut(Make(name, [.. Tone(6), "-c:a", "aac", "-movflags", "+faststart", "-output_ts_offset", "3600"])));
        Rest(decoder);
        Assert.EndsWith(": it may be cut short, copy it again", decoder.Problem, StringComparison.Ordinal);
    }

    /// <summary>A cut file first asked for a place beyond the cut says so too: an item that begins there, or a decoder opened late.</summary>
    [Fact]
    public void ACutFileOpenedBeyondTheCutIsSaid()
    {
        using var decoder = new FfmpegAudioDecoder(Cut(Make("film.mp4", [.. Picture, .. Tone(6), "-c:v", "mpeg4", "-c:a", "aac", "-movflags", "+faststart"])));
        decoder.Seek(5 * Second);
        Assert.Equal(0, decoder.Skip(480));
        Assert.EndsWith(": it may be cut short, copy it again", decoder.Problem, StringComparison.Ordinal);
    }

    /// <summary>Whole files, read to their ends, then from a place before it and one beyond it, say nothing: also those whose length FFmpeg only
    /// guesses, or whose sound ends before their picture.</summary>
    [Fact]
    public void AWholeFileSaysNothing()
    {
        // Half quiet, half noise: a length guessed from the first packets' rate is far too long.
        string[] uneven = ["-f", "lavfi", "-i", "aevalsrc=if(gt(t\\,3)\\,random(0)-0.5\\,0):s=44100:d=6"];
        string[] film = [.. Picture, .. Tone(3), "-c:v", "mpeg4"];
        // Cut from longer ones without encoding: their edit lists leave some of what they hold out at both ends.
        string[] trimmed = ["-ss", "1.3", "-i", Make("long.mp4", [.. Picture, .. Tone(6), "-c:v", "mpeg4", "-g", "25", "-c:a", "aac"]), "-t", "3.1", "-c", "copy"];
        string[] files =
        [
            Make("trimmed.mp4", trimmed), Make("trimmed.mov", trimmed), Make("trimmed.m4a", [.. trimmed, "-vn"]),
            Make("vbr.mp3", [.. uneven, "-c:a", "libmp3lame", "-q:a", "4", "-write_xing", "0", "-id3v2_version", "0"]),
            Make("xing.mp3", [.. uneven, "-c:a", "libmp3lame", "-q:a", "4"]),
            Make("bare.aac", [.. uneven, "-c:a", "aac"]),
            Make("a.m4a", Tone(4)), Make("a.wav", Tone(4)), Make("a.flac", Tone(4)), Make("a.aiff", Tone(4)), Make("a.wma", [.. Tone(4), "-c:a", "wmav2"]),
            Make("a.ogg", [.. Tone(4), "-c:a", "libvorbis"]), Make("a.opus", [.. Tone(4), "-c:a", "libopus"]), Make("a.mka", [.. Tone(4), "-c:a", "aac"]),
            Make("a.ts", [.. Tone(4), "-c:a", "aac"]), Make("wv.mka", [.. Tone(4), "-c:a", "wavpack"]), Make("f.wv.mkv", [.. film, "-c:a", "wavpack"]),
            Make("f.mp4", [.. film, "-c:a", "aac"]), Make("f.mov", [.. film, "-c:a", "pcm_s16le"]), Make("f.mkv", [.. film, "-c:a", "aac"]),
            Make("f.avi", [.. film, "-c:a", "pcm_s16le"]), Make("f.flv", [.. Picture, .. Tone(3), "-c:v", "flv1", "-ar", "44100", "-c:a", "aac"]),
            Make("f.ts", [.. film, "-c:a", "aac"]), Make("f.wmv", [.. Picture, .. Tone(3), "-c:v", "wmv2", "-c:a", "wmav2"]),
        ];
        Assert.All(files, file =>
        {
            using var decoder = new FfmpegAudioDecoder(file);
            var length = Rest(decoder);
            Assert.InRange(length, 5 * Rate / 2, 7 * Rate);
            Assert.Equal("", decoder.Problem);
            foreach (var place in (long[])[length - 4800, length + 10 * Rate, 0])
            {
                decoder.Seek(FfmpegAudioDecoder.SampleToNs(place));
                Rest(decoder);
                Assert.Equal("", decoder.Problem);
            }
        });
    }

    /// <summary>Two places in one sentence are told apart: with tenths where their seconds are the same.</summary>
    [Theory]
    [InlineData(20.31, 20.62, "0:20.3", "0:20.6")]
    [InlineData(19.95, 20.62, "0:19", "0:20")]
    [InlineData(61.99, 61.04, "1:01.9", "1:01.0")]
    public void TwoPlacesAreToldApart(double one, double other, string first, string second) =>
        Assert.Equal((first, second), SoundPlace.At((long)Math.Round(one * Second), (long)Math.Round(other * Second)));

    /// <summary>A part cut out of a longer recording keeps the recording's times, and some containers count its length from their 0: it is whole. So is
    /// a WAV of a packed sound, whose times FFmpeg counts wrong.</summary>
    [Theory]
    [InlineData("part.mka", "pcm_s16le", 10)]
    [InlineData("part.webm", "libopus", 10)]
    [InlineData("part.opus", "libopus", 10)]
    [InlineData("part.ogg", "libvorbis", 10)]
    [InlineData("part.wma", "wmav2", 1)]
    [InlineData("long.wav", "wmav2", 0)]
    public void AWholePartOfARecordingSaysNothing(string name, string codec, int begins)
    {
        var seconds = begins == 0 ? 400 : 4;
        var file = Make(name, [.. Tone(seconds), "-c:a", codec, "-output_ts_offset", begins.ToString(CultureInfo.InvariantCulture)]);
        using var decoder = new FfmpegAudioDecoder(file);
        Assert.InRange(Rest(decoder), seconds * (long)Rate - 4096, seconds * (long)Rate + 9600);
        Assert.Equal("", decoder.Problem);
        decoder.Seek((seconds - 2) * Second);
        Rest(decoder);
        Assert.Equal("", decoder.Problem);
    }

    /// <summary>A transport stream with more damage in one place than is read past says that it is damaged.</summary>
    [Fact]
    public void AStreamDamagedTooFarSaysSo()
    {
        var whole = File.ReadAllBytes(Make("whole.ts", [.. Tone(8), "-c:a", "mp2"]));
        var half = whole.Length / 2 / 188 * 188;
        using (var file = File.Create(At("bad.ts")))
        {
            file.Write(whole.AsSpan(0, half));
            file.SetLength(half + 188L * 400_000);
            file.Seek(0, SeekOrigin.End);
            file.Write(whole.AsSpan(half));
        }
        using var decoder = new FfmpegAudioDecoder(At("bad.ts"));
        Assert.InRange(Rest(decoder), 3 * Rate, 5 * Rate);
        Assert.Matches("^bad\\.ts's sound cannot be read from 0:0[34] on \\(Invalid data found when processing input\\): check the file, ", decoder.Problem);
    }

    /// <summary>A film whose sound begins with an edit of nothing and is trimmed at its end is whole: it says nothing.</summary>
    [Fact]
    public void ASoundTrimmedAtItsEndSaysNothing()
    {
        // 6.8 s of sound, played after 1 s of nothing from its 2 s on for 3 s: a cutting program writes that over the edit FFmpeg made.
        var file = Make("late.mov", [.. Picture, "-itsoffset", "1", .. Tone(6.8), "-c:v", "mpeg4", "-c:a", "alac"]);
        var bytes = File.ReadAllBytes(file);
        int Word(int from) => BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(from));
        // Each edit: how long, in the film's own parts of a second; from where in the sound's, or -1 for nothing; its rate.
        var edits = bytes.AsSpan().LastIndexOf("elst"u8) + 12;
        var second = Word(edits);
        Assert.Equal((2, -1, 6.8 * second, 0), (Word(edits - 4), Word(edits + 4), Word(edits + 12), Word(edits + 16)));
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(edits + 12), 3 * second);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(edits + 16), 2 * Rate);
        File.WriteAllBytes(file, bytes);
        using var decoder = new FfmpegAudioDecoder(file);
        Assert.InRange(Rest(decoder), 39 * Rate / 10, 41 * Rate / 10);
        Assert.Equal("", decoder.Problem);
    }

    /// <summary>A read that fails is no end: it is said with FFmpeg's reason, and a seek once the file reads again takes it back.</summary>
    [Theory]
    [InlineData("tone.wav")]
    [InlineData("first.mp4")]
    [InlineData("last.mov")]
    public async Task AReadThatFailsIsSaidUntilItIsHeardAgain(string name)
    {
        // Enough of it that what FFmpeg reads ahead is little; the index at the front, or at the end.
        string[] how = name == "tone.wav" ? ["-ac", "2"] : name == "first.mp4" ? ["-c:a", "aac", "-b:a", "512k", "-ac", "2", "-movflags", "+faststart"] : ["-c:a", "pcm_s16le", "-ac", "2"];
        var bytes = await File.ReadAllBytesAsync(Make(name, [.. Tone(20), .. how]));
        await using var share = new Share(name, bytes) { BreaksAt = bytes.Length / 2, GoesOnAt = name == "last.mov" ? bytes.AsSpan().LastIndexOf("moov"u8) - 4 : int.MaxValue };
        using var decoder = new FfmpegAudioDecoder(share.Url);
        Assert.Equal(Rate, decoder.Skip(Rate));
        Assert.Equal("", decoder.Problem);
        var heard = Rate + Rest(decoder);
        Assert.InRange(heard, 9 * Rate, 11 * Rate);
        Assert.StartsWith(string.Create(CultureInfo.InvariantCulture, $"{name}'s sound cannot be read from 0:{heard / Rate:00} on ("), decoder.Problem, StringComparison.Ordinal);
        Assert.EndsWith("): check the file, and the drive or network it is on", decoder.Problem, StringComparison.Ordinal);
        var said = decoder.Problem;
        decoder.Seek(15 * Second);
        Assert.Equal((0, said), (decoder.Skip(480), decoder.Problem));

        share.BreaksAt = int.MaxValue;
        decoder.Seek(15 * Second);
        Assert.Equal((480, ""), (decoder.Skip(480), decoder.Problem));
        Assert.InRange(Rest(decoder), 5 * Rate - 480, 5 * Rate + 1024);
        Assert.Equal("", decoder.Problem);
    }

    /// <summary>So too where it fails while the file's first bytes are read, from which FFmpeg goes back to the file's beginning by itself.</summary>
    [Fact]
    public async Task ADriveThatFailsAsAnItemBeginsIsHeardAgain()
    {
        var bytes = await File.ReadAllBytesAsync(Make("item.m4a", [.. Tone(20), "-c:a", "aac", "-b:a", "128k"]));
        await using var share = new Share("item.m4a", bytes) { GoesOnAt = bytes.AsSpan().LastIndexOf("moov"u8) - 4, BreaksAt = 20_000 };
        using var decoder = new FfmpegAudioDecoder(share.Url);
        Assert.InRange(Rest(decoder), Rate / 2, 3 * Rate);
        Assert.Contains("cannot be read from 0:0", decoder.Problem, StringComparison.Ordinal);
        share.BreaksAt = 0;
        for (var n = 0; n < 3; n++)
        {
            decoder.Seek(2 * Second);
            Assert.Equal(0, decoder.Skip(480));
        }
        share.BreaksAt = int.MaxValue;
        decoder.Seek(5 * Second);
        Assert.InRange(Rest(decoder), 15 * Rate, 15 * Rate + 2048);
        Assert.Equal("", decoder.Problem);
    }

    /// <summary>A live stream recorded from its middle, its fragments' times the stream's: it is whole and says nothing.</summary>
    [Theory]
    [InlineData("live.mp4", true)]
    [InlineData("live.m4a", false)]
    public void AStreamRecordedFromItsMiddleSaysNothing(string name, bool film)
    {
        var whole = File.ReadAllBytes(Make(name, [.. film ? Picture : [], .. Tone(6), .. film ? (string[])["-c:v", "mpeg4", "-g", "25"] : [], "-c:a", "aac",
            "-movflags", film ? "frag_keyframe+empty_moov+default_base_moof" : "empty_moov+default_base_moof", .. film ? (string[])[] : ["-frag_duration", "1000000"]]));
        using (var file = File.Create(At("middle" + Path.GetExtension(name))))
        {
            var fragments = 0;
            for (var at = 0; at < whole.Length;)
            {
                var (length, kind) = (BinaryPrimitives.ReadInt32BigEndian(whole.AsSpan(at)), Encoding.ASCII.GetString(whole, at + 4, 4));
                fragments += kind == "moof" ? 1 : 0;
                // The index at the end would tell of fragments that are not there.
                if (kind is "ftyp" or "moov" || (fragments > 3 && kind is "moof" or "mdat" && fragments > 3))
                    file.Write(whole.AsSpan(at, length));
                at += length;
            }
            Assert.InRange(fragments, 5, 7);
        }
        using var decoder = new FfmpegAudioDecoder(At("middle" + Path.GetExtension(name)));
        Assert.InRange(Rest(decoder), 2 * Rate, 7 * Rate);
        Assert.Equal("", decoder.Problem);
    }

    /// <summary>A part cut out of a recording without encoding and written in fragments states the length of what it leaves out too: it is whole and
    /// says nothing.</summary>
    [Theory]
    [InlineData("part.mp4", true)]
    [InlineData("part.m4a", false)]
    public void AWholeTrimmedPartInFragmentsSaysNothing(string name, bool film)
    {
        var whole = Make("whole.mp4", [.. Picture, .. Tone(6), "-c:v", "mpeg4", "-g", "50", "-c:a", "aac"]);
        using var decoder = new FfmpegAudioDecoder(Make(name, ["-ss", "1.3", "-i", whole, .. film ? (string[])[] : ["-vn", "-frag_duration", "1000000"], "-c", "copy",
            "-movflags", "frag_keyframe+delay_moov"]));
        Assert.InRange(Rest(decoder), 4 * Rate, 7 * Rate);
        Assert.Equal("", decoder.Problem);
    }

    /// <summary>A film written in fragments counts its sound's length from its times' 0, not from where the sound begins: one whose sound begins late is
    /// whole and says nothing.</summary>
    [Theory]
    [InlineData("1.7", "0")]
    [InlineData("0.5", "0")]
    [InlineData("0", "100")]
    [InlineData("1.7", "100")]
    public void AWholeFilmInFragmentsWhoseSoundBeginsLateSaysNothing(string late, string from)
    {
        using var decoder = new FfmpegAudioDecoder(Make("late.mp4", [.. Picture, "-itsoffset", late, .. Tone(6), "-c:v", "mpeg4", "-g", "25", "-c:a", "aac",
            "-output_ts_offset", from, "-movflags", "+dash+delay_moov", "-frag_duration", "1000000"]));
        Assert.InRange(Rest(decoder), 6 * Rate, 8 * Rate);
        Assert.Equal("", decoder.Problem);
    }

    /// <summary>One that was cut off says so, by the same measure: with a table of its fragments its sound's length is counted from its times' 0, without
    /// one from where the sound begins.</summary>
    [Theory]
    [InlineData("dash+delay_moov", "1")]
    [InlineData("dash+delay_moov", "3")]
    [InlineData("frag_keyframe+delay_moov", "1")]
    [InlineData("frag_keyframe+delay_moov", "3")]
    public void AFilmInFragmentsWhoseSoundBeginsLateSaysWhereItWasCut(string flags, string late)
    {
        var whole = File.ReadAllBytes(Make("late.mp4", [.. Picture, "-itsoffset", late, .. Tone(6), "-c:v", "mpeg4", "-g", "25", "-c:a", "aac", "-movflags", flags]));
        File.WriteAllBytes(At("cut.mp4"), whole[..(whole.Length * 6 / 10)]);
        using (var decoder = new FfmpegAudioDecoder(At("late.mp4")))
        {
            Rest(decoder);
            Assert.Equal("", decoder.Problem);
        }
        using var cut = new FfmpegAudioDecoder(At("cut.mp4"));
        Rest(cut);
        Assert.EndsWith(": it may be cut short, copy it again", cut.Problem, StringComparison.Ordinal);
    }

    /// <summary>A recording in fragments that was broken off, its last times beyond what was written: that is said.</summary>
    [Theory]
    [InlineData("cut.mp4", true)]
    [InlineData("cut.m4a", false)]
    public void AFragmentedRecordingThatWasBrokenOffIsSaid(string name, bool film)
    {
        var whole = File.ReadAllBytes(Make("whole" + Path.GetExtension(name), [.. film ? Picture : [], .. Tone(5), .. film ? (string[])["-c:v", "mpeg4", "-g", "50"] : [], "-c:a", "aac",
            "-movflags", film ? "frag_keyframe+empty_moov+default_base_moof" : "empty_moov+default_base_moof", .. film ? (string[])[] : ["-frag_duration", "2000000"]]));
        // Broken off early in its last fragment.
        var last = 0;
        for (var at = 0; at < whole.Length; at += BinaryPrimitives.ReadInt32BigEndian(whole.AsSpan(at)))
            last = whole.AsSpan(at + 4, 4).SequenceEqual("mdat"u8) ? at : last;
        File.WriteAllBytes(At(name), whole[..(last + (BinaryPrimitives.ReadInt32BigEndian(whole.AsSpan(last)) / 8))]);
        using var decoder = new FfmpegAudioDecoder(At(name));
        Rest(decoder);
        Assert.Matches("^cut\\.m(p4|4a)'s sound ends at 0:04, but the file says 0:05", decoder.Problem);
    }

    /// <summary>One file over HTTP, as a share that drops the line: nothing of it from <see cref="BreaksAt"/> to <see cref="GoesOnAt"/> is sent. Each
    /// connection is answered by itself: a player that goes to another place opens the next before it lets the last one go. It sends as fast as it is
    /// read, for an ask may read the whole way to a place, and a test hundreds of megabytes.</summary>
    internal sealed class Share : IAsyncDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _stop = new();
        private readonly byte[] _file;
        private readonly Task _serving;
        private readonly string _name;
        private volatile int _breaksAt;

        public Share(string name, byte[] file)
        {
            (_name, _file) = (name, file);
            _listener.Start();
            _serving = ServeAsync();
        }

        public int BreaksAt { get => _breaksAt; set => _breaksAt = value; }

        public int GoesOnAt { get; init; } = int.MaxValue;

        public string Url => string.Create(CultureInfo.InvariantCulture, $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}/show/{_name}");

        private async Task ServeAsync()
        {
            var answers = new List<Task>();
            try
            {
                while (true)
                    answers.Add(AnswerAsync(await _listener.AcceptTcpClientAsync(_stop.Token)));
            }
            catch (OperationCanceledException)
            {
                // Disposed.
            }
            await Task.WhenAll(answers);
        }

        /// <summary>The player's end of the line gets a buffer of one size. Over HTTP FFmpeg reads on to a place no further ahead than that buffer holds,
        /// through a break as well, where in a file it would go there; and Linux makes the buffer larger, up to megabytes, for what comes fast. This one is
        /// smaller than the way to any place a test goes on to, and holds more than one of the large pieces this line sends: a smaller one waits for a timer
        /// at each. The player is in this process, and waits for the answer. Windows says one size throughout.</summary>
        private static void FixesTheBuffer(TcpClient client)
        {
            if (!OperatingSystem.IsLinux())
                return;
            var (port, name) = (((IPEndPoint)client.Client.RemoteEndPoint!).Port, new byte[16]);
            foreach (var end in Directory.EnumerateFileSystemEntries("/proc/self/fd"))
            {
                // A place in the list that is no socket has no name of one; the list's own is closed by the time it is asked.
                var (fd, length) = (int.Parse(Path.GetFileName(end), CultureInfo.InvariantCulture), name.Length);
                if (getsockname(fd, name, ref length) != 0 || name[0] != (int)AddressFamily.InterNetwork || BinaryPrimitives.ReadUInt16BigEndian(name.AsSpan(2)) != port)
                    continue;
                Assert.Equal(0, setsockopt(fd, level: 1, option: 8, BitConverter.GetBytes(131_072), sizeof(int)));
                return;
            }
            // The player has gone again: nobody reads the answer.
        }

        [DllImport("libc")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        private static extern int getsockname(int socket, byte[] name, ref int length);

        [DllImport("libc")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        private static extern int setsockopt(int socket, int level, int option, byte[] value, int length);

        private async Task AnswerAsync(TcpClient client)
        {
            using var held = client;
            try
            {
                FixesTheBuffer(client);
                var stream = client.GetStream();
                using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
                var from = 0;
                while (await reader.ReadLineAsync(_stop.Token) is { Length: > 0 } line)
                {
                    if (line.StartsWith("Range: bytes=", StringComparison.OrdinalIgnoreCase))
                        from = int.Parse(line[13..line.IndexOf('-', StringComparison.Ordinal)], CultureInfo.InvariantCulture);
                }
                var head = string.Create(CultureInfo.InvariantCulture,
                    $"HTTP/1.1 206 Partial Content\r\nAccept-Ranges: bytes\r\nContent-Range: bytes {from}-{_file.Length - 1}/{_file.Length}\r\nContent-Length: {_file.Length - from}\r\nConnection: close\r\n\r\n");
                await stream.WriteAsync(Encoding.ASCII.GetBytes(head), _stop.Token);
                await stream.WriteAsync(_file.AsMemory(from, from >= GoesOnAt ? _file.Length - from : Math.Max(0, Math.Min(_file.Length, BreaksAt) - from)), _stop.Token);
            }
            catch (IOException)
            {
                // The player went to another place: its next connection asks for it.
            }
            catch (OperationCanceledException)
            {
                // Disposed.
            }
        }

        public async ValueTask DisposeAsync()
        {
            await _stop.CancelAsync();
            await _serving;
            _listener.Dispose();
            _stop.Dispose();
        }
    }
}
