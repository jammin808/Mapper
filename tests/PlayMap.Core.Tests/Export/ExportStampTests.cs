using System.Collections.Immutable;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using PlayMap.Core.Export;
using PlayMap.Core.Model;

namespace PlayMap.Core.Tests.Export;

/// <summary>The three hashes a set of backup files is known by: each field of the model counts as what it is, and one nobody has placed as
/// picture.</summary>
public sealed class ExportStampTests
{
    private static readonly HashSet<string> Used = ["it"];

    /// <summary>Every field the show's file can hold, by its path without the numbers of its lists, down to what holds no field.</summary>
    private static readonly ImmutableArray<string> Fields = Walked();

    private static ImmutableArray<string> Walked()
    {
        var paths = new SortedSet<string>(StringComparer.Ordinal);
        var above = new Stack<Type>();
        void Walk(Type type, string path)
        {
            type = Nullable.GetUnderlyingType(type) ?? type;
            if (type.IsArray)
                type = type.GetElementType()!;
            else if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ImmutableArray<>))
                type = type.GetGenericArguments()[0];
            type = Nullable.GetUnderlyingType(type) ?? type;
            // A thing within its own kind has no field its kind has not.
            if (type.Assembly != typeof(Project).Assembly || type.IsEnum || above.Contains(type))
            {
                paths.Add(path);
                return;
            }
            above.Push(type);
            foreach (var (name, of) in Members(type))
                Walk(of, path.Length == 0 ? name : $"{path}.{name}");
            above.Pop();
        }
        Walk(typeof(Project), "");
        return [.. paths];
    }

    /// <summary>What of a type is written: as the file's own options say, or, for one with a converter of its own, whatever can be set.</summary>
    private static IEnumerable<(string Name, Type Type)> Members(Type type)
    {
        var info = ProjectJson.Compact.GetTypeInfo(type);
        return info.Kind == JsonTypeInfoKind.Object ? info.Properties.Select(p => (p.Name, p.PropertyType))
            : type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(p => p.CanWrite && p.GetIndexParameters().Length == 0 && p.GetCustomAttribute<JsonIgnoreAttribute>() is null)
                .Select(p => (JsonNamingPolicy.CamelCase.ConvertName(p.Name), p.PropertyType));
    }

    /// <summary>A show with one field, <paramref name="value"/> in it, in a library's item that the set uses where it is a library's.</summary>
    private static JsonNode With(string path, string value)
    {
        JsonNode node = value;
        foreach (var name in path.Split('.').Reverse())
            node = new JsonObject { [name] = node };
        if (path.Split('.')[0] is var library and ("media" or "fxAssets") && node[library] is JsonObject item)
        {
            node[library] = null;
            item["id"] ??= "it";
            node[library] = new JsonArray(item);
        }
        return node;
    }

    private static ExportStamp Of(JsonNode show) => ExportStamp.Of(show, Used, [], []);

    [Fact]
    public void EachFieldOfTheModelChangesTheHashOfItsPlaceAlone()
    {
        Assert.InRange(Fields.Length, 300, 5000);
        foreach (var path in Fields.Where(f => f is not ("media.id" or "fxAssets.id")))
        {
            var said = Of(With(path, "one")).Changed(Of(With(path, "another")));
            Assert.Equal((path, ExportStamp.Place(path) switch
            {
                StampPart.Nothing => "",
                StampPart.Media => "the media",
                StampPart.Calibration => "the calibration",
                _ => "the show",
            }), (path, said));
        }
    }

    /// <summary>A place kept for a field that is gone would be the next field's of that name, whatever it means.</summary>
    [Fact]
    public void EachPlaceIsOfAFieldTheModelHas() =>
        Assert.Empty(ExportStamp.Placed.Where(p => !Fields.Any(f => f == p || f.StartsWith(p + ".", StringComparison.Ordinal))));

    [Theory]
    [InlineData("aFieldToCome")]
    [InlineData("outputs.aFieldToCome")]
    [InlineData("outputs.fx.slots.aFieldToCome")]
    [InlineData("stage.aFieldToCome.name")]
    [InlineData("media.aFieldToCome")]
    [InlineData("settings.aFieldToCome")]
    public void AFieldNobodyPlacedIsPicture(string path)
    {
        Assert.Equal(StampPart.Show, ExportStamp.Place(path));
        Assert.Equal("the show", Of(With(path, "one")).Changed(Of(With(path, "another"))));
    }

    /// <summary>What a person would expect of each kind, said by name: these are what the lists are for.</summary>
    [Theory]
    [InlineData("name", StampPart.Nothing)]
    [InlineData("guides", StampPart.Nothing)]
    [InlineData("fleet", StampPart.Nothing)]
    [InlineData("control", StampPart.Nothing)]
    [InlineData("settings.calibrationKeep", StampPart.Nothing)]
    [InlineData("outputs.name", StampPart.Nothing)]
    [InlineData("outputs.enabled", StampPart.Show)]
    [InlineData("outputs.source", StampPart.Show)]
    [InlineData("outputs.fx.slots.mix", StampPart.Show)]
    [InlineData("outputs.warp.pin", StampPart.Calibration)]
    [InlineData("outputs.blend.gamma", StampPart.Calibration)]
    [InlineData("outputs.masks", StampPart.Calibration)]
    [InlineData("outputs.masks.name", StampPart.Nothing)]
    [InlineData("outputs.measured", StampPart.Calibration)]
    [InlineData("outputs.width", StampPart.Calibration)]
    [InlineData("stage.projectors.position", StampPart.Calibration)]
    [InlineData("playlists.items.durationNs", StampPart.Show)]
    [InlineData("playlists.items.label", StampPart.Nothing)]
    [InlineData("generators.params", StampPart.Show)]
    [InlineData("tempo.bpm", StampPart.Show)]
    [InlineData("settings.frameRate", StampPart.Show)]
    public void ThePlacesReadAsAPersonWouldSayThem(string path, StampPart part) => Assert.Equal(part, ExportStamp.Place(path));

    [Fact]
    public void ListsCountByTheirOrderTheLibraryDoesNot()
    {
        static JsonNode Show(string list, params string[] ids) => new JsonObject { [list] = new JsonArray([.. ids.Select(i => new JsonObject { ["id"] = i, ["kind"] = "k" + i })]) };
        static ExportStamp Stamp(JsonNode show) => ExportStamp.Of(show, new HashSet<string> { "a", "b" }, [], []);
        // Which output is first, or which layer lies over which, is a picture's business.
        Assert.Equal("the show", Stamp(Show("outputs", "a", "b")).Changed(Stamp(Show("outputs", "b", "a"))));
        Assert.Equal("", Stamp(Show("media", "a", "b")).Changed(Stamp(Show("media", "a", "b", "c"))));
        Assert.Equal("the show", Stamp(Show("media", "a", "b")).Changed(Stamp(Show("media", "a"))));
        Assert.Equal("", Of(JsonNode.Parse("""{"tempo":{"bpm":120,"tap":1}}""")!).Changed(Of(JsonNode.Parse("""{"tempo":{"tap":1,"bpm":120}}""")!)));
    }

    /// <summary>A name with a dot in it is a key of a list by name, not a way further down.</summary>
    [Fact]
    public void ATableByNameIsReadWhole()
    {
        static JsonNode Params(string key, double value) => new JsonObject { ["generators"] = new JsonArray(new JsonObject { ["params"] = new JsonObject { [key] = value } }) };
        Assert.Equal("the show", Of(Params("a.name", 1)).Changed(Of(Params("a.name", 2))));
        Assert.Equal("the show", Of(Params("name", 1)).Changed(Of(Params("name", 2))));
    }

    [Fact]
    public void FilesAndWhatWasJudgedCount()
    {
        var show = Project.CreateDefault("Tour");
        static StampFile Clip(string hash) => new("md_1", StampPart.Media, hash);
        static StampFile Mesh(string hash) => new("ms_1", StampPart.Calibration, hash);
        ExportStamp Stamp(IEnumerable<StampFile> files, params string[] judged) => ExportStamp.Of(show, Used, files, judged);
        var was = Stamp([Clip("sha256:1"), Mesh("sha256:2")], "fx one is kept off the air");
        Assert.Equal("", was.Changed(Stamp([Mesh("sha256:2"), Clip("sha256:1")], "fx one is kept off the air")));
        Assert.Equal("the media", was.Changed(Stamp([Clip("sha256:3"), Mesh("sha256:2")], "fx one is kept off the air")));
        Assert.Equal("the calibration", was.Changed(Stamp([Clip("sha256:1"), Mesh("sha256:3")], "fx one is kept off the air")));
        Assert.Equal("the show", was.Changed(Stamp([Clip("sha256:1"), Mesh("sha256:2")])));
        Assert.Equal("the media, the calibration and the show", was.Changed(Stamp([])));
        Assert.All([was.Media, was.Calibration, was.Show], h => Assert.Matches("^sha256:[0-9a-f]{64}$", h));
    }

    /// <summary>What was made of a show is known again from its file.</summary>
    [Fact]
    public void AShowReadFromItsFileIsTheSameShow()
    {
        var show = Project.CreateDefault("Tour");
        Assert.Equal("", ExportStamp.Of(show, Used, [], []).Changed(ExportStamp.Of(ProjectJson.Deserialize(ProjectJson.Serialize(show)), Used, [], [])));
        Assert.Equal("", ExportStamp.Of(show, Used, [], []).Changed(ExportStamp.Of(show with { Name = "Another" }, Used, [], [])));
    }
}
