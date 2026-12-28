using PlayMap.Core.Bus;
using PlayMap.Core.Fleet;
using PlayMap.Core.Model;
using PlayMap.Core.Preflight;
using PlayMap.Engine.Optimise;
using PlayMap.Media;

namespace PlayMap.Engine.Fleet;

/// <summary>Preflight's backup rows (wp2-backup): on a backup, its mirror identical (the primary's revision, clock and feed) and every
/// file and optimised version the show names here; on a primary, each backup identical; on a node that holds the show, every route
/// reachable (its projector answers and says its input); a fenced node red with the way out; a solo node with no routes one grey row.</summary>
internal sealed class BackupPreflight : IPreflightCheck
{
    public string Section => "backup";

    public PreflightDepth MinDepth => PreflightDepth.Quick;

    public TimeSpan Budget => TimeSpan.FromSeconds(4);

    public async Task<IReadOnlyList<PreflightRow>> RunAsync(PreflightContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        var engine = context.Engine;
        var node = engine.Services.Settings.NodeId;
        var rows = new List<PreflightRow>();
        if (engine.Services.Backup is not { } backup)
            return rows;
        var role = backup.Settings;
        var project = engine.Store.Project;
        switch (role.Role)
        {
            case FleetRoles.Fenced:
                rows.Add(new PreflightRow("backup:fenced", node, Section, "Fenced", Light.Red, "fenced",
                    $"{role.Of} has the show (epoch {role.Epoch}): this node's outputs are held black", $"FLEET BACKUP {role.Of}"));
                return rows;
            case FleetRoles.Backup:
                var mirror = backup.Mirror();
                var state = mirror?.State ?? "joining";
                // A lost mirror is offered the line that joins it anew only while no subscription stands (a quiet link keeps its
                // subscription, which FLEET BACKUP refuses); the state, words and line come from one look at the link.
                rows.Add(new PreflightRow("backup:mirror", node, Section, "Mirror of " + (mirror?.Name is { Length: > 0 } n ? n : role.Of),
                    BackupNode.MirrorLight(state), state, mirror?.Words ?? "", mirror?.Rejoin));
                var missing = Missing(engine, project, backup.MissingShowFiles);
                rows.Add(missing.Count == 0
                    ? new PreflightRow("backup:files", node, Section, "Files and versions", Light.Green, "all here", "every file and optimised version the show names is here, verified by its hash", null)
                    : new PreflightRow("backup:files", node, Section, "Files and versions", Light.Amber,
                        missing.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) + " missing",
                        $"{string.Join(", ", missing.Take(3).Select(m => m.Words))}{(missing.Count > 3 ? " …" : "")} — the backup cannot play what the primary plays",
                        missing.Select(m => m.Fix(role.Of)).FirstOrDefault(f => f is not null)));
                break;
            default:
                foreach (var m in backup.Feed.Members)
                {
                    var facts = engine.Services.FleetPeers?.Peers().FirstOrDefault(p => p.Id == m.Node)?.Health?.Facts;
                    var mirrored = facts is { Role: FleetRoles.Backup } f && f.Of == node ? f.Mirror : "";
                    rows.Add(new PreflightRow("backup:" + m.Node, node, Section, (facts?.Name ?? m.Name) + " (hot backup)",
                        BackupNode.MirrorLight(mirrored), mirrored.Length > 0 ? mirrored : "not heard",
                        mirrored == "identical" ? "same show, versions, clock and air" : $"its mirror is {(mirrored.Length > 0 ? mirrored : "not heard in its health")}", null));
                }
                break;
        }
        if (!project.Fleet.Routes.IsDefaultOrEmpty)
        {
            if (engine.Services.Devices is not { } devices)
            {
                rows.Add(new PreflightRow("backup:routes", node, Section, "Routes", Light.Grey, "not read", "projector control is not on this node: its routes cannot be read", null));
            }
            else
            {
                // Every projector asked at once (2 s each at most), within the section's budget.
                var routes = project.Fleet.Routes;
                var read = await Task.WhenAll(routes.Select(r => EngineCore.RouteReadAsync(devices, r, project.FindDevice(r.DeviceId)?.Name ?? r.DeviceId, engine.Services.FleetTime))).ConfigureAwait(false);
                for (var i = 0; i < routes.Length; i++)
                {
                    var r = routes[i];
                    var words = read[i];
                    var reached = words.EndsWith("· reachable", StringComparison.Ordinal);
                    rows.Add(new PreflightRow("route:" + r.OutputId, node, Section, "Route " + (project.FindOutput(r.OutputId)?.Name ?? r.OutputId),
                        reached ? Light.Green : Light.Red, reached ? "reachable" : "unreachable", words, reached ? null : "FLEET ROUTE TEST"));
                }
            }
        }
        if (rows.Count == 0)
            rows.Add(new PreflightRow("backup", node, Section, "Hot backup", Light.Grey, "none", "no machine backs this one up and it backs up none", null));
        return rows;
    }

    /// <summary>A missing media file or version (fetched by its line), or what no line fetches (<paramref name="MediaId"/> ""): a file the
    /// show names beside its folder, which the mirror asks for again itself, an image sequence, whose pictures do not travel, and the package
    /// that brings such titles.</summary>
    private sealed record MissingFile(string MediaId, string? VersionId, string Words)
    {
        public string? Fix(string of) => MediaId.Length == 0 ? null
            : VersionId is null ? $"MEDIA FETCH {MediaId} FROM {of}" : $"MEDIA FETCH {MediaId} VERSION {VersionId} FROM {of}";
    }

    private static List<MissingFile> Missing(EngineCore engine, Project project, IReadOnlyList<string> showFiles)
    {
        var store = engine.Services.Media;
        var list = new List<MissingFile>();
        if (store is null)
            return [.. showFiles.Select(Beside)];
        // A package's titles come together, with the one import.
        list.AddRange(project.Media.Where(m => SequenceHere.Is(m) && !SequenceHere.Plays(store, m)).Select(m => project.PackageOf(m.Id)).OfType<MediaPackage>().Distinct()
            .Select(k => new MissingFile("", null, $"import {k.Words} here (a mirror takes nothing in: FLEET SOLO before it, FLEET BACKUP after)")));
        foreach (var m in project.Media.Where(m => m.IsFile))
        {
            if (SequenceHere.Is(m))
            {
                if (project.PackageOf(m.Id) is null && !SequenceHere.Plays(store, m))
                    list.Add(new MissingFile("", null, $"{m.Name} (an image sequence does not travel: {SequenceHere.Ways(store, m)})"));
            }
            else if (ContentHasher.IsValid(m.ContentHash) && !BackupNode.Holds(store, project, m))
                list.Add(new MissingFile(m.Id, null, m.Name));
            foreach (var v in m.Versions.Where(v => ContentHasher.IsValid(v.ContentHash) && store.PathForHash(v.ContentHash) is null))
                list.Add(new MissingFile(m.Id, v.Id, $"{m.Name} {v.Id} ({v.To})"));
        }
        list.AddRange(showFiles.Select(Beside));
        return list;
    }

    private static MissingFile Beside(string path) => new("", null, path + " (beside the show; asked for again every 2 s)");
}
