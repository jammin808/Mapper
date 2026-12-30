using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PlayMap.Core.Model;

namespace PlayMap.Core.Export;

/// <summary>What a field of the show is to its backup files.</summary>
public enum StampPart
{
    /// <summary>It cannot change a picture or a sound of theirs.</summary>
    Nothing,
    Media,
    Calibration,

    /// <summary>All else, and whatever nobody has placed.</summary>
    Show,
}

/// <summary>A file the show is drawn from: whose it is, and the hash of its bytes ("sha256:…").</summary>
public readonly record struct StampFile(string Id, StampPart Part, string Hash);

/// <summary>The show its backup files were made of, as three hashes: what plays, how it is mapped, and all the rest. Two stamps that are
/// alike say the files are the show's; where one differs it says which kind of thing was changed.
///
/// <para>It fails closed: a field counts as picture unless it is on a list here, so one the model gains later makes a set stale until
/// somebody has placed it. A false "stale" costs an export; a false "current" costs the show.</para></summary>
public sealed record ExportStamp(string Media, string Calibration, string Show)
{
    /// <summary>What cannot change a picture: names and tags, how the desk lays things out, how the calibration was come by, the show's rules, who
    /// controls it and who backs it up, and what is sent elsewhere. A path covers all under it that has no place of its own.</summary>
    private static readonly string[] OfNothing =
    [
        "name", "show", "fleet", "control", "timecode", "sends", "leds", "guides", "packages", "optimise", "generatorPresets",
        "settings.defaultTransition", "settings.defaultTransitionNs", "settings.syncLatencyMs", "settings.calibrationKeep", "settings.calibrationGate",
        "media.name", "media.location", "media.tags", "media.versions", "media.use", "fxAssets.name", "fxAssets.path",
        "playlists.name", "playlists.chase", "playlists.items.label", "playlists.items.tcIn", "playlists.items.fx.slots.name", "playlists.items.fx.slots.originNs",
        "generators.name", "generators.originNs", "generators.morph",
        "canvases.name", "canvases.fx.slots.name", "canvases.fx.slots.originNs",
        "canvases.layers.name", "canvases.layers.fx.slots.name", "canvases.layers.fx.slots.originNs",
        "stage.scans", "stage.cameras", "stage.devices", "stage.site", "stage.controls", "stage.surveys", "stage.aligns", "stage.calibrations",
        "stage.meshes.name", "stage.viewpoints.name", "stage.stacks.name",
        "stage.surfaces.name", "stage.surfaces.locked", "stage.surfaces.color", "stage.surfaces.tags", "stage.surfaces.masks.name",
        "stage.surfaces.fx.slots.name", "stage.surfaces.fx.slots.originNs",
        "stage.projectors.name", "stage.projectors.color", "stage.projectors.locked", "stage.projectors.calibrationId", "stage.projectors.fallbackId", "stage.projectors.stagedId",
        "outputs.name", "outputs.plan", "outputs.latencyMs", "outputs.framesInFlight", "outputs.calibrationId", "outputs.fallbackId", "outputs.stagedId", "outputs.masks.name",
        "outputs.fx.slots.name", "outputs.fx.slots.originNs",
    ];

    private static readonly string[] OfCalibration =
    [
        "outputs.warp", "outputs.masks", "outputs.blend", "outputs.color", "outputs.width", "outputs.height", "outputs.rotation", "outputs.measured",
        "stage.meshes", "stage.projectors", "stage.stacks", "stage.surfaces.pixel",
    ];

    private static readonly string[] OfMedia = ["media.contentHash", "media.sizeBytes", "fxAssets"];

    private static readonly FrozenDictionary<string, StampPart> Places = OfNothing.Select(p => (p, StampPart.Nothing))
        .Concat(OfCalibration.Select(p => (p, StampPart.Calibration))).Concat(OfMedia.Select(p => (p, StampPart.Media)))
        .ToFrozenDictionary(p => p.Item1, p => p.Item2, StringComparer.Ordinal);

    /// <summary>The paths that have a place of their own.</summary>
    public static ImmutableArray<string> Placed => Places.Keys;

    /// <summary>A field's place, by its path in the show's JSON without the numbers of its lists ("outputs.warp.pin"): its own, or that of the
    /// nearest above it.</summary>
    public static StampPart Place(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        for (var at = path.Length; at > 0; at = path.LastIndexOf('.', at - 1))
        {
            if (Places.TryGetValue(path[..at], out var part))
                return part;
        }
        return StampPart.Show;
    }

    /// <param name="project">The show.</param>
    /// <param name="used">The library's items and effect files the set is drawn from, by id: another one added, changed or taken out changes
    /// nothing.</param>
    /// <param name="files">What was read of the files themselves.</param>
    /// <param name="judged">What decides a picture beside the show: an effect this node keeps off the air, an output that has no file.</param>
    public static ExportStamp Of(Project project, IReadOnlySet<string> used, IEnumerable<StampFile> files, IEnumerable<string> judged)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(used);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(judged);
        return Of(JsonSerializer.SerializeToNode(project, ProjectJson.Compact)!, used, files, judged);
    }

    internal static ExportStamp Of(JsonNode show, IReadOnlySet<string> used, IEnumerable<StampFile> files, IEnumerable<string> judged)
    {
        using var sums = new Sums();
        void Walk(JsonNode? node, string path, string at)
        {
            if (Places.TryGetValue(path, out var whole) && whole == StampPart.Nothing)
                return;
            switch (node)
            {
                case JsonObject members:
                    // By name: the same settings in another order are the same settings.
                    foreach (var (name, value) in members.OrderBy(m => m.Key, StringComparer.Ordinal))
                    {
                        var key = JsonEncodedText.Encode(name).ToString();
                        Walk(value, path.Length == 0 ? key : $"{path}.{key}", $"{at}.{key}");
                    }
                    if (members.Count == 0)
                        sums.Add(Place(path), at, "{}");
                    break;
                case JsonArray items:
                    var library = path is "media" or "fxAssets";
                    for (var i = 0; i < items.Count; i++)
                    {
                        var id = library ? items[i]!["id"]!.GetValue<string>() : "";
                        if (!library)
                            Walk(items[i], path, string.Create(CultureInfo.InvariantCulture, $"{at}[{i}]"));
                        else if (used.Contains(id))
                            Walk(items[i], path, $"{at}[{JsonEncodedText.Encode(id)}]");
                    }
                    if (items.Count == 0 && !library)
                        sums.Add(Place(path), at, "[]");
                    break;
                default:
                    sums.Add(Place(path), at, node?.ToJsonString() ?? "null");
                    break;
            }
        }
        Walk(show, "", "");
        foreach (var file in files.OrderBy(f => f.Id, StringComparer.Ordinal))
            sums.Add(file.Part, "file " + JsonEncodedText.Encode(file.Id), file.Hash);
        foreach (var said in judged.Order(StringComparer.Ordinal))
            sums.Add(StampPart.Show, "judged", JsonEncodedText.Encode(said).ToString());
        return new ExportStamp(sums.Of(StampPart.Media), sums.Of(StampPart.Calibration), sums.Of(StampPart.Show));
    }

    /// <summary>What was changed between this stamp and the show's own now ("the media and the calibration"); "" when nothing was.</summary>
    public string Changed(ExportStamp now)
    {
        ArgumentNullException.ThrowIfNull(now);
        var parts = new[] { (Media, now.Media, "the media"), (Calibration, now.Calibration, "the calibration"), (Show, now.Show, "the show") }
            .Where(p => p.Item1 != p.Item2).Select(p => p.Item3).ToList();
        return parts.Count < 2 ? string.Concat(parts) : string.Join(", ", parts[..^1]) + " and " + parts[^1];
    }

    /// <summary>One hash for each part.</summary>
    private sealed class Sums : IDisposable
    {
        private readonly IncrementalHash[] _sums = [.. Enum.GetValues<StampPart>().Select(_ => IncrementalHash.CreateHash(HashAlgorithmName.SHA256))];

        /// <summary>One value at its place. Neither holds a line's end of its own, so no two lists of them read alike.</summary>
        public void Add(StampPart part, string at, string value) => _sums[(int)part].AppendData(Encoding.UTF8.GetBytes($"{at}={value}\n"));

        public string Of(StampPart part) => "sha256:" + Convert.ToHexStringLower(_sums[(int)part].GetHashAndReset());

        public void Dispose()
        {
            foreach (var sum in _sums)
                sum.Dispose();
        }
    }
}
