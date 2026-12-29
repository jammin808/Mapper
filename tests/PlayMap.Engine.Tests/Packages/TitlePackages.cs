using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using PlayMap.Core.Media.Packages;
using PlayMap.Core.Model;
using PlayMap.Engine.Host;
using PlayMap.Engine.Tests.Host;
using PlayMap.Media.Packages;

namespace PlayMap.Engine.Tests.Packages;

/// <summary>Delivery packages for a test to take in: copies of the one Patterns made, which the media suite keeps, and what is made of it.</summary>
internal static class TitlePackages
{
    /// <summary>What Patterns' package is called, and the people in it: two of 28 pictures of 64 × 36 at 24 a second.</summary>
    public const string Name = "Titles", First = "p0001", Second = "id-1042";

    private static string Fixture(string name, [CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "PlayMap.Media.Tests", "Fixtures", name));

    /// <summary>Patterns' own package as it made it, of one person at 960 × 540 and 59.94 pictures a second.</summary>
    public static string Wide => Fixture("patterns-package-wide");

    /// <summary>A package's folder is deleted on a node that runs. The node opens each new title once to check it, and Windows deletes no file
    /// that is open, so as a person would this tries again until the node has let go; where the disk would delete it all the same, what is
    /// open is looked for first.</summary>
    public static async Task RemoveAsync(string folder)
    {
        var left = "";
        Assert.True(await Eventually.TrueAsync(() =>
        {
            try
            {
                new DirectoryInfo(folder).DeleteClosed();
                return true;
            }
            catch (DirectoryNotFoundException)
            {
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                left = ex.Message;
                return false;
            }
        }, 60_000), left);
    }

    private static string Copy(string from, string folder)
    {
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            var path = Path.Combine(folder, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.Copy(file, path);
        }
        return folder;
    }

    /// <summary>Patterns' own package of stills: one picture a person.</summary>
    public static string MakeStills(string folder) => Copy(Fixture("patterns-package-still"), folder);

    /// <summary>A package of stills of these people: the word for each, the name beside it and which of the 28 pictures of one title, which two may share.</summary>
    public static string MakeStills(string folder, int release, params (string Word, string Name, int Picture)[] people)
    {
        MakeStills(folder);
        Directory.Delete(Path.Combine(folder, "media", Second), recursive: true);
        foreach (var (word, _, picture) in people)
        {
            var own = Directory.CreateDirectory(Path.Combine(folder, "media", word, "64x36")).FullName;
            File.Copy(Path.Combine(Fixture("patterns-package"), "media", Second, "64x36", string.Create(CultureInfo.InvariantCulture, $"{Second}_64x36_{picture:00000}.png")),
                Path.Combine(own, word + "_64x36.png"));
        }
        File.WriteAllText(Path.Combine(folder, PackageManifest.People), "Number,Name,Role,Company\r\n" + string.Concat(people.Select(p => $"{p.Word},{p.Name},,\r\n")));
        string[] words = [.. people.Select(p => p.Word)];
        Change(folder, list =>
        {
            list["release"] = release;
            list["sheet"]!["shown"] = words.Length;
            list["media"]!["outputs"] = Outputs(words);
        }, set => set["people"] = new JsonArray([.. words.Select(w => (JsonNode)w)]));
        return folder;
    }

    private static JsonArray Outputs(IEnumerable<string> people) => new([.. people.Select(n => new JsonObject
    {
        ["folder"] = $"media/{n}/64x36", ["person"] = n, ["width"] = 64, ["height"] = 36, ["shape"] = "wide",
    })]);

    /// <summary>Patterns' own package, as <paramref name="release"/>.</summary>
    public static string Make(string folder, int release = 3)
    {
        Copy(Fixture("patterns-package"), folder);
        Change(folder, list => list["release"] = release);
        return folder;
    }

    /// <summary>A package of as many people as asked, no two of whom have the same two pictures, nor two releases from 3 on.</summary>
    public static string MakeLarge(string folder, int people, int release = 3)
    {
        Make(folder, release);
        var pictures = Directory.GetFiles(Path.Combine(folder, "media"), "*.png", SearchOption.AllDirectories).Order(StringComparer.Ordinal).ToArray();
        var (bytes, seen) = (pictures.Select(File.ReadAllBytes).DistinctBy(b => PackageManifest.HashOf(b)).ToArray(), (release - 3) * people);
        Directory.Delete(Path.Combine(folder, "media", First), recursive: true);
        Directory.Delete(Path.Combine(folder, "media", Second), recursive: true);
        string[] names = [.. Enumerable.Range(1, people).Select(n => "p" + n.ToString("D4", CultureInfo.InvariantCulture))];
        foreach (var name in names)
        {
            var own = Directory.CreateDirectory(Path.Combine(folder, "media", name, "64x36")).FullName;
            File.WriteAllBytes(Path.Combine(own, name + "_64x36_00000.png"), bytes[seen % bytes.Length]);
            File.WriteAllBytes(Path.Combine(own, name + "_64x36_00001.png"), bytes[seen / bytes.Length]);
            seen++;
        }
        Change(folder, list =>
        {
            list["media"]!["frames"] = 2;
            list["media"]!.AsObject().Remove("hold");
            list["sheet"]!["shown"] = people;
            list["media"]!["outputs"] = Outputs(names);
        }, set =>
        {
            (set["frames"], set["firstHoldFrame"], set["firstOutFrame"]) = (2, null, null);
            set["people"] = new JsonArray([.. names.Select(n => (JsonNode)n)]);
        });
        return folder;
    }

    /// <summary>Another first picture for one of the people: a title that was drawn anew.</summary>
    public static void Redraw(string folder, string person)
    {
        var own = Path.Combine(folder, "media", person, "64x36", person + "_64x36_000");
        File.Copy(own + "09.png", own + "00.png", overwrite: true);
        Change(folder);
    }

    /// <summary>Another name beside one of the people's words, as a list in another order has it.</summary>
    public static void Rename(string folder, string from, string to)
    {
        var people = Path.Combine(folder, PackageManifest.People);
        File.WriteAllText(people, File.ReadAllText(people).Replace(from, to, StringComparison.Ordinal));
        Change(folder);
    }

    /// <summary>The package with one person's titles left out.</summary>
    public static void LeaveOut(string folder, string person)
    {
        Directory.Delete(Path.Combine(folder, "media", person), recursive: true);
        static void Drop(JsonNode all, Func<JsonNode, bool> gone)
        {
            foreach (var one in all.AsArray().Where(n => gone(n!)).ToList())
                all.AsArray().Remove(one);
        }
        Change(folder, list =>
        {
            list["sheet"]!["shown"] = 1;
            Drop(list["media"]!["outputs"]!, o => o["person"]!.GetValue<string>() == person);
        }, set => Drop(set["people"]!, p => p.GetValue<string>() == person));
    }

    /// <summary>One of the people's first picture with no picture in it: its header and its parts are as they should be.</summary>
    public static void Damage(string folder, string person)
    {
        var path = Path.Combine(folder, "media", person, "64x36", person + "_64x36_00000.png");
        var bytes = File.ReadAllBytes(path);
        var data = bytes.AsSpan(bytes.AsSpan().IndexOf("IDAT"u8) + 4);
        data[..^16].Clear();
        File.WriteAllBytes(path, bytes);
        Change(folder);
    }

    /// <summary>Lists the package's files as they are now, in both of its lists, once <paramref name="change"/> has said what else is
    /// different.</summary>
    private static void Change(string folder, Action<JsonNode>? change = null, Action<JsonNode>? inSet = null)
    {
        var listPath = Path.Combine(folder, PackageManifest.FileName);
        var setPath = Path.Combine(folder, "media", "patterns-export.json");
        var list = JsonNode.Parse(File.ReadAllText(listPath))!;
        var set = JsonNode.Parse(File.ReadAllText(setPath))!;
        change?.Invoke(list);
        inSet?.Invoke(set);
        (string Path, FileInfo File)[] files = [.. new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.AllDirectories)
            .Select(f => (Path.GetRelativePath(folder, f.FullName).Replace(Path.DirectorySeparatorChar, '/'), f)).OrderBy(f => f.Item1, StringComparer.Ordinal)];
        set["files"] = new JsonObject(files.Where(f => f.Path.StartsWith("media/", StringComparison.Ordinal) && f.File.FullName != setPath)
            .Select(f => KeyValuePair.Create<string, JsonNode?>(f.Path["media/".Length..], f.File.Length)));
        File.WriteAllText(setPath, set.ToJsonString());
        list["files"] = new JsonArray([.. files.Where(f => f.Path != PackageManifest.FileName).Select(f => new JsonObject
        {
            ["path"] = f.Path, ["size"] = new FileInfo(f.File.FullName).Length, ["hash"] = PackageManifest.HashOf(File.ReadAllBytes(f.File.FullName)),
        })]);
        File.WriteAllText(listPath, list.ToJsonString());
    }

    /// <summary>What somebody pressed in Patterns, beside the package.</summary>
    public static void Approve(string folder, string by = "Mara Fenn") => File.WriteAllText(Path.Combine(folder, PackageManifest.ApprovalName),
        new JsonObject
        {
            ["kind"] = "patterns package approval", ["version"] = 1, ["package"] = Read(folder).Hash, ["by"] = by, ["at"] = "2026-12-24T15:06:55Z",
        }.ToJsonString());

    public static PackageManifest Read(string folder) => PackageManifest.Read(File.ReadAllBytes(Path.Combine(folder, PackageManifest.FileName))).Manifest
        ?? throw new JsonException("the test's own package is refused");

    /// <summary>A node's media, which a test sweeps itself.</summary>
    public static MediaBackend Media(string home) => new(new NodeHome(home), NullLogger.Instance, new PackageStore(home, new RoomyDisk())) { SweepsItself = false };

    /// <summary>A package in a node's folder, as an import leaves it.</summary>
    public static StoredPackage Stored(string home, string folder) =>
        new PackageStore(home, new RoomyDisk()).Import(folder) is { Package: { } package } ? package : throw new IOException("the test's own package was not taken in");

    /// <summary>Other bytes in a file whose size and time stay.</summary>
    public static void Spoil(string path)
    {
        var time = File.GetLastWriteTimeUtc(path);
        File.WriteAllBytes(path, new byte[new FileInfo(path).Length]);
        File.SetLastWriteTimeUtc(path, time);
    }
}

/// <summary>The machine's disk, whose free room nobody can tell: what it has left decides no test of a package.</summary>
internal class RoomyDisk : PackageDisk
{
    public override long? FreeBytes(string folder) => null;
}
