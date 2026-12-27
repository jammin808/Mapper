using System.Globalization;
using System.Text.Json;
using PlayMap.Core.Model;

namespace PlayMap.Core.Tests.Model;

/// <summary>Half of a UTF-16 pair is no character, and a project's text that holds one is malformed: refused with the place it stands at,
/// whether it is written out or escaped, in a value or a key. Only what a show remembers of a drawing reads as none for it.</summary>
public sealed class HalfPairTests
{
    private const string Uuid = "22222222-0000-4000-8000-000000000003";

    private static Project Drawn()
    {
        var at = Transform3.Identity;
        var from = new DrawnFrom(Uuid, "venue.mvr", 12, new(1, 1, 1), 6, new(0, 0, 0), new(0, 0, 0), at);
        var surface = new Surface("sf_1", "Wall", "ms_1", at, [], SurfaceContent.Empty, 1, [], true, false, "#9AA5B1", ["drawing"]) { Drawing = from };
        return Project.CreateDefault("Show").WithStage(st => st with { Surfaces = [surface], Drawings = [new("hall.mvr", at) { Uuids = ["a"] }, new("venue.mvr", at) { Uuids = [Uuid] }] });
    }

    private static string With(string text, string was, string now)
    {
        var at = text.IndexOf(was, StringComparison.Ordinal);
        Assert.True(at >= 0, was);
        return text[..at] + now + text[(at + was.Length)..];
    }

    [Theory]
    [InlineData("\\ud800", "name")]
    [InlineData("Caf\\uDE00 x", "name")]
    [InlineData("\\ud83d\\ud83d\\ude00", "name")]
    public void AHalfInAValueIsRefusedWithItsPlace(string half, string place)
    {
        var text = With(ProjectJson.Serialize(Project.CreateDefault("Show")), "\"Show\"", $"\"{half}\"");
        var why = Assert.ThrowsAny<JsonException>(() => ProjectJson.Read(text)).Message;
        Assert.Contains("half of a UTF-16 pair", why, StringComparison.Ordinal);
        Assert.EndsWith(" at " + place, why, StringComparison.Ordinal);
        Assert.ThrowsAny<JsonException>(() => ProjectJson.Deserialize(text));
    }

    [Theory]
    [InlineData("\"#000000\"", "\"\\ud800\"", " at canvases/0/background")]
    [InlineData("\"background\"", "\"back\\ud800\"", " in a key at canvases/0")]
    public void AHalfDeepInTheTextIsRefusedWithItsPlace(string was, string now, string place) =>
        Assert.EndsWith(place, Assert.ThrowsAny<JsonException>(() => ProjectJson.Read(With(ProjectJson.Serialize(Project.CreateDefault("Show")), was, now))).Message, StringComparison.Ordinal);

    [Fact]
    public void AHalfWrittenOutIsRefusedWithItsLine()
    {
        var text = With(ProjectJson.Serialize(Project.CreateDefault("Show")), "\"Show\"", "\"Sh\ud800ow\"");
        var line = text[..text.IndexOf('\ud800', StringComparison.Ordinal)].Count(c => c == '\n') + 1;
        var why = Assert.ThrowsAny<JsonException>(() => ProjectJson.Read(text)).Message;
        Assert.EndsWith(string.Create(CultureInfo.InvariantCulture, $" on line {line}"), why, StringComparison.Ordinal);
        Assert.ThrowsAny<JsonException>(() => ProjectJson.ParseTree("{\"\udc00\":1}"));
    }

    [Fact]
    public void AWholePairAndWhatOnlyLooksLikeAHalfAreText()
    {
        var text = ProjectJson.Serialize(Project.CreateDefault("Show"));
        Assert.Equal("\ud83d\ude00", ProjectJson.Read(With(text, "\"Show\"", "\"\\ud83d\\ude00\"")).Project.Name);
        Assert.Equal("\ud83d\ude00", ProjectJson.Read(With(text, "\"Show\"", "\"\ud83d\ude00\"")).Project.Name);
        Assert.Equal("\\ud800", ProjectJson.Read(With(text, "\"Show\"", "\"\\\\ud800\"")).Project.Name);
        Assert.Equal("Show", ProjectJson.Read("// \\ud800\n" + text).Project.Name);
    }

    [Fact]
    public void AnEditThatBringsAHalfIsRefused()
    {
        var canvas = Project.CreateDefault("Show").Canvases[0];
        foreach (var json in new[] { "\"\\ud800\"", "\"\ud800\"", "bare \udc00 word" })
        {
            var why = Assert.Throws<EditRefusedException>(() => ProjectJson.SetPath(canvas, "name", json)).Message;
            Assert.Contains("half of a UTF-16 pair", why, StringComparison.Ordinal);
        }
        Assert.Contains("half of a UTF-16 pair", Assert.Throws<EditRefusedException>(() => ProjectJson.SetPath(Drawn().Stage.Surfaces[0], "drawing", $$"""{"uuid":"{{Uuid}}","file":"\ud800"}""")).Message, StringComparison.Ordinal);
        Assert.ThrowsAny<JsonException>(() => ProjectJson.DeserializeEntity<Canvas>("{\"name\":\"\\ud800\"}"));
    }

    /// <summary>What a show remembers of a drawing never keeps it from opening, and a whole record beside a broken one stands.</summary>
    [Theory]
    [InlineData("\"uuid\": \"" + Uuid + "\"", "\"uuid\": \"\\ud800\"")]
    [InlineData("\"triangles\"", "\"triangles\\ud800\"")]
    public void AHalfInWhatASurfaceRemembersLeavesItNoRecord(string was, string now)
    {
        var read = ProjectJson.Read(With(ProjectJson.Serialize(Drawn()), was, now)).Project;
        Assert.Null(read.Stage.Surfaces[0].Drawing);
        Assert.Equal("Wall", read.Stage.Surfaces[0].Name);
        Assert.Equal(2, read.Stage.Drawings!.Value.Length);
    }

    [Theory]
    [InlineData("\"hall.mvr\"", "\"\\udbff\"")]
    [InlineData("\"a\"", "\"\\udbff\"")]
    public void AHalfInAStagesRecordLeavesTheOthers(string was, string now)
    {
        var read = ProjectJson.Read(With(ProjectJson.Serialize(Drawn()), was, now)).Project;
        Assert.Equal("venue.mvr", Assert.Single(read.Stage.Drawings!.Value).File);
        Assert.NotNull(read.Stage.Surfaces[0].Drawing);
    }
}
