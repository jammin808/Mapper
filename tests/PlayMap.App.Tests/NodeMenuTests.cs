using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Microsoft.Extensions.Logging.Abstractions;
using PlayMap.App.Link;
using PlayMap.App.ViewModels;
using PlayMap.Core.Bus;
using PlayMap.Core.Content;
using PlayMap.Core.Mapping;
using PlayMap.Core.Model;
using PlayMap.Core.Modulation;
using PlayMap.Core.Numerics;
using PlayMap.Core.Time;
using PlayMap.Core.Wire;
using PlayMap.Engine;
using PlayMap.Engine.Host;
using PlayMap.Engine.Optimise;

namespace PlayMap.App.Tests;

/// <summary>What an object's right-click menu, inspector and badges hold follows from what the object is, never from how its id is
/// spelled: a node's own ids ("sf1a2b3c4d"), the demo's ("sf_wall") and a hand-written show's ("plate1") all have the same, and every
/// entry a real engine's objects have by their kind sends a line that engine takes.</summary>
public partial class NodeMenuTests
{
    /// <summary>Every kind of id the model has, and what a row of the desk about such an object says it is; null where the desk names no
    /// row of its own for it (it is edited inside its owner's inspector, or on a card).</summary>
    private static readonly Dictionary<string, string?> Kinds = new(StringComparer.Ordinal)
    {
        [Ids.Media] = "media",
        [Ids.Playlist] = "playlist",
        [Ids.PlaylistItem] = "item",
        [Ids.Generator] = "generator",
        [Ids.Surface] = "surface",
        [Ids.Mesh] = "mesh",
        [Ids.Projector] = "projector",
        [Ids.Output] = "output",
        [Ids.Camera] = "camera",
        [Ids.Viewpoint] = "viewpoint",
        [Ids.Scan] = "scan",
        [Ids.Canvas] = null,
        [Ids.Layer] = null,
        [Ids.Mask] = null,
        [Ids.Project] = null,
        [Ids.Device] = null,
        [Ids.Pin] = null,
        [Ids.ControlSurface] = null,
        [Ids.ControlBinding] = null,
        [Ids.TimecodeSource] = null,
        [Ids.Send] = null,
        [Ids.Fx] = null,
        [Ids.FxAsset] = null,
        [Ids.GeneratorPreset] = null,
        [Ids.LedNode] = null,
        [Ids.LedFixture] = null,
        [Ids.LedType] = null,
        [Ids.MediaVersion] = null,
        [Ids.ControlPoint] = null,
        [Ids.Survey] = null,
        [Ids.Stack] = null,
        [Ids.Align] = null,
        [Ids.Calibration] = null,
        [Ids.FleetMember] = null,
    };

    private const string Inputs = """{"inputs":[{"id":"in_arena","name":"Arena (NDI)"}]}""";

    [GeneratedRegex(@"\b([a-z]{2})_[A-Za-z0-9]+\b", RegexOptions.CultureInvariant)]
    private static partial Regex DemoId();

    /// <summary>The demo show with every id spelled anew; <paramref name="ids"/> is each demo id's new one.</summary>
    private static Project Respelled(Func<string, string> spell, out Dictionary<string, string> ids)
    {
        var made = new Dictionary<string, string>(StringComparer.Ordinal);
        var json = DemoId().Replace(ProjectJson.SerializeEntity(DemoProject.Create()), m =>
        {
            if (!made.TryGetValue(m.Value, out var id))
                made[m.Value] = id = spell(m.Groups[1].Value);
            return id;
        });
        ids = made;
        return JsonSerializer.Deserialize<Project>(json, ProjectJson.Compact)!;
    }

    /// <summary>A desk on a show, with an input to use and a score for an output and a projector.</summary>
    private static DeskHarness DeskOn(Project project)
    {
        var desk = new DeskHarness(project: project);
        desk.Link.SetSection("videoio", Inputs);
        desk.Link.SetSection("calibration", $$"""
            {"targets":[{"id":"{{project.Outputs[0].Id}}","name":"O","kind":"output","light":"green"},
                        {"id":"{{project.Stage.Projectors[0].Id}}","name":"P","kind":"projector","light":"green"}]}
            """);
        DeskHarness.Pump();
        return desk;
    }

    /// <summary>Every object the desk has a row or an inspector for, each inspector as its row opens it.</summary>
    private static List<IMenuTarget> Targets(MainViewModel main)
    {
        var all = new List<IMenuTarget>();
        void Inspected(InspectorHost host)
        {
            DeskHarness.Pump();
            all.Add(host.Current!);
        }

        foreach (var node in main.Map.Outliner.SelectMany(g => g.Nodes).ToList())
        {
            main.Map.Select(node.Kind, node.Id);
            Inspected(main.Map.Inspector);
        }
        object[] playing = [.. main.Play.Media, .. main.Play.Generators, .. main.Play.Playlists, .. main.Play.Playlists.SelectMany(l => l.Items)];
        foreach (var row in playing)
        {
            main.Play.Selected = row;
            Inspected(main.Play.Inspector);
        }
        all.AddRange(DeskVerbRuleTests.Walk(main).Targets);
        return all;
    }

    private static IEnumerable<DeskAction> Flat(IEnumerable<DeskAction> actions) => actions.SelectMany(a => Flat(a.Children).Prepend(a));

    /// <summary>What the desk shows about each object, in its order, with the ids spelled as the demo's.</summary>
    private static async Task<List<string>> Shown(Project project, Dictionary<string, string> ids)
    {
        await using var desk = DeskOn(project);
        var demo = ids.ToDictionary(p => p.Value, p => p.Key, StringComparer.Ordinal);
        string Demo(string text) => demo.Aggregate(text, (t, p) => t.Replace(p.Key, p.Value, StringComparison.Ordinal));
        return [.. Targets(desk.Main).Select(t => Demo($"{t.GetType().Name} {t.Id} is {t.Kind}: "
            + string.Join(", ", Flat(desk.Main.ExtrasFor(t)).Select(a => $"{a.Id} = {a.Verb}"))
            + " | " + string.Join(", ", desk.Main.SectionsFor(t).Select(s => s.GetType().Name))))];
    }

    [AvaloniaFact]
    public async Task AnObjectsMenuAndInspectorAreTheSameHoweverItsIdIsSpelled()
    {
        var demo = await Shown(Respelled(p => p + "_x" + Guid.NewGuid().ToString("N")[..12], out var asDemo), asDemo);
        Assert.Contains(demo, s => s.Contains("gen.fx.", StringComparison.Ordinal));
        Assert.Contains(demo, s => s.Contains("ScoreCardViewModel", StringComparison.Ordinal));
        // The node's own ids.
        Assert.Equal(demo, await Shown(Respelled(Ids.New, out var asNode), asNode));
        // A hand-written show's: any word of the id alphabet, whatever two letters it begins with.
        var n = 0;
        Assert.Equal(demo, await Shown(Respelled(_ => "plate" + (++n).ToString("000", CultureInfo.InvariantCulture), out var asHand), asHand));
    }

    [AvaloniaFact]
    public async Task EveryRowSaysWhatItsObjectIsForEveryKindOfIdANodeMakes()
    {
        var prefixes = typeof(Ids).GetFields(BindingFlags.Public | BindingFlags.Static).Where(f => f.IsLiteral && f.FieldType == typeof(string))
            .Select(f => (string)f.GetRawConstantValue()!).ToList();
        // A kind of id the model gains says here whether the desk has a row for it.
        Assert.Equal(prefixes.Order(StringComparer.Ordinal), Kinds.Keys.Order(StringComparer.Ordinal));

        await using var desk = DeskOn(Respelled(Ids.New, out var ids));
        var made = ids.Values.ToHashSet(StringComparer.Ordinal);
        var rows = Targets(desk.Main).Where(t => made.Contains(t.Id)).ToList();
        Assert.All(rows, t => Assert.Equal(Kinds[t.Id[..2]], t.Kind));
        foreach (var (prefix, kind) in Kinds)
            Assert.Equal(kind is not null, rows.Any(t => t.Id.StartsWith(prefix, StringComparison.Ordinal)));
    }

    /// <summary>The desk's link to an engine in this process: its lines run on the engine as a desk's do, and its STATE and project are
    /// the engine's own.</summary>
    private sealed class NodeLink : IEngineLink
    {
        private static readonly SessionInfo Desk = SessionInfo.Desk("desk");
        private readonly EngineCore _engine;

        public NodeLink(EngineCore engine)
        {
            _engine = engine;
            engine.StateChanged += OnState;
            engine.ProjectChanged += OnProject;
        }

        /// <summary>Every line and its reply, in the order sent.</summary>
        public List<(string Line, Task<WireReply> Reply)> Sent { get; } = [];

        public LinkStatus Status => LinkStatus.Live;

        public string NodeName => "Node";

        public string NodeId => "0badc0de";

        public (string Json, long Revision) State => _engine.State();

        public (string Json, long Revision) Project => _engine.ProjectJson();

        public event Action<LinkStatus>? StatusChanged
        {
            add { _ = value; }      // an engine in this process is always live
            remove { _ = value; }
        }

        public event Action<long>? StateChanged;

        public event Action<long>? ProjectChanged;

        public Task<WireReply> SendAsync(string line, CancellationToken ct = default)
        {
            var reply = Task.Run(async () =>
            {
                if (!WireGrammar.TryParse(line, out var parsed, out var error))
                    return new WireReply(false, error?.Reason ?? "the line does not parse");
                var r = await _engine.HandleAsync(parsed, Desk, ct);
                return new WireReply(r.Ok, r.Payload ?? r.Effect);
            }, ct);
            Sent.Add((line, reply));
            return reply;
        }

        private void OnState(long revision) => StateChanged?.Invoke(revision);

        private void OnProject(long revision) => ProjectChanged?.Invoke(revision);

        public ValueTask DisposeAsync()
        {
            _engine.StateChanged -= OnState;
            _engine.ProjectChanged -= OnProject;
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>A desk attached to an engine in this process. What the desk waits for is a fact of its own mirror, looked at until it
    /// is there.</summary>
    private sealed class Node : IAsyncDisposable
    {
        public Node(EngineServices? services = null)
        {
            Engine = new EngineCore(services ?? EngineServices.ForTests(new ManualClock(5_000_000_000)));
            Link = new NodeLink(Engine);
            Main = new MainViewModel(new DeskSession(a => Dispatcher.UIThread.Post(a)));
            Main.Attach(Link, "Node");
        }

        public EngineCore Engine { get; }

        public NodeLink Link { get; }

        public MainViewModel Main { get; }

        public async Task<string> Ok(string line)
        {
            var reply = await Link.SendAsync(line, Ct);
            Assert.True(reply.Ok, $"{line} → {reply.Text}");
            return reply.Text;
        }

        public static async Task Until(Func<bool> there, string what)
        {
            var waited = Stopwatch.StartNew();
            for (DeskHarness.Pump(); !there(); DeskHarness.Pump())
            {
                Assert.True(waited.Elapsed < TimeSpan.FromMinutes(1), what + " never came");
                await Task.Delay(10, Ct);
            }
        }

        /// <summary>Runs an entry as its press does, and answers what the engine said to its line.</summary>
        public async Task<WireReply> Press(DeskAction entry)
        {
            var line = entry.Verb;
            var before = Link.Sent.Count;
            await entry.Command.ExecuteAsync();
            var (_, reply) = Assert.Single(Link.Sent.Skip(before), s => s.Line == line);
            return await reply;
        }

        public async ValueTask DisposeAsync()
        {
            await Main.DisposeAsync();
            await Link.DisposeAsync();
            await Engine.DisposeAsync();
        }
    }

    private static bool Has(MainViewModel main, IMenuTarget target, string entry) => main.ExtrasFor(target).Any(a => a.Id == entry);

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EveryEntryAnObjectMadeOnANodeHasByItsKindSendsALineTheEngineTakes(bool handWritten)
    {
        await using var node = new Node();
        var main = node.Main;

        // Each object is made by a line; its id is the node's, or one a hand-written show could have.
        var hand = 0;
        Task<string> Add(string kind, string fields) => node.Ok($"ADD {kind} {{" + (handWritten ? $"\"id\":\"plate{++hand}\"," : "") + fields + "}");
        var mesh = await Add("mesh", "\"name\":\"Wall\",\"primitive\":\"plane\"");
        var projector = await Add("projector", "\"name\":\"Left\"");
        var surface = await Add("surface", $"\"name\":\"Wall\",\"meshId\":\"{mesh}\"");
        var output = await Add("output", $"\"name\":\"Left\",\"mode\":\"projector\",\"projectorId\":\"{projector}\"");
        var generator = await Add("generator", "\"name\":\"Snow\",\"kind\":\"particles.field\"");
        var playlist = await Add("playlist", "\"name\":\"Show\"");
        await node.Ok($"PLAYLIST ADD {playlist} generator:{generator}");
        // A live input whose sender this node cannot receive: it is an input all the same, and nothing is dialled.
        var input = await Add("media", "\"name\":\"Arena\",\"kind\":\"stream\",\"location\":\"ndi:CAM (Arena)\"");
        node.Engine.VideoIo.Reconcile(node.Engine.Store.Project);
        node.Engine.FactsChanged();

        OutlinerNode Row(string id) => main.Map.Outliner.SelectMany(g => g.Nodes).Single(n => n.Id == id);
        await Node.Until(() => main.Map.Outliner.SelectMany(g => g.Nodes).Any(n => n.Id == output)
            && main.Play.Playlists.Any(l => l.Id == playlist && l.Items.Count == 1), "the objects made");
        await Node.Until(() => Has(main, Row(surface), "gen.fx") && Has(main, Row(surface), "gen.input") && Has(main, Row(surface), "show.lock"), "what the node says it can do");
        // The projector's score is on its inspector, and what its card does the engine does; an output has a score once a camera gave
        // it one, and the solve waits for pins.
        main.Map.Select(Row(projector).Kind, projector);
        DeskHarness.Pump();
        IMenuTarget card = Assert.Single(main.SectionsFor(main.Map.Inspector.Current!).OfType<PlayMap.App.ViewModels.Map.ScoreCardViewModel>());
        Assert.Equal(projector, card.Id);
        async Task Card(string id)
        {
            var entry = card.MenuActions.Single(a => a.Id == id);
            await Node.Until(() => entry.Command.CanExecute(null), id);
            var reply = await node.Press(entry);
            Assert.True(reply.Ok, $"{id} → {reply.Text}");
        }

        await Card("calibration.accept");
        var pose = node.Engine.Store.Project.FindProjector(projector)!.Pose;
        await node.Ok($"SET {projector} pose {ProjectJson.SerializeEntity(pose with { Position = pose.Position + new Vec3d(0.5, 0, 0) })}");
        await Card("calibration.save");
        await Card("calibration.fallback");
        Assert.Equal(pose, node.Engine.Store.Project.FindProjector(projector)!.Pose);
        Assert.Contains("0 pins", (await node.Press(card.MenuActions.Single(a => a.Id == "calibration.resolve"))).Text, StringComparison.Ordinal);

        var tried = new HashSet<string>(StringComparer.Ordinal);
        var shown = new SortedSet<string>(StringComparer.Ordinal);
        var refused = new List<string>();
        foreach (var target in Targets(main))
        {
            foreach (var entry in Flat(main.ExtrasFor(target)).Where(a => a.IsAvailable && !a.HasChildren))
            {
                if (!tried.Add(entry.Verb))
                    continue;
                shown.Add($"{target.Kind} {string.Join('.', entry.Id.Split('.').Take(2))}");
                var line = entry.Verb;
                if (await node.Press(entry) is { Ok: false } no)
                    refused.Add($"{line} → {no.Text}");
                if (entry.Id != "show.lock")
                    continue;
                // The lock shows on the object's row, and is let go again: it holds the object against the entries after it.
                Assert.Equal("LOCK " + target.Id, line);
                await Node.Until(() => entry.Verb == "UNLOCK " + target.Id, "the lock");
                Assert.Contains(main.BadgesFor(target), b => b.Id == "lock");
                Assert.True((await node.Press(entry)).Ok);
                await Node.Until(() => entry.Verb == line, "the lock's end");
            }
        }
        Assert.Empty(refused);
        // A live input has no version to make: its row carries no Optimise.
        Assert.Contains(Targets(main), t => t.Id == input && t.Kind == "media");
        // Bind follows from an object's own actions; every other entry from its kind.
        Assert.Equal(["generator gen.mod", "item show.lock", "output gen.fx", "output show.lock", "playlist show.lock", "projector show.lock",
            "surface gen.fx", "surface gen.input", "surface show.lock"], shown.Where(s => !s.EndsWith(" gen.bind", StringComparison.Ordinal)));
    }

    [AvaloniaFact]
    public async Task ModulateOffersEachGeneratorTheNumbersTheEngineBindsAndNoOther()
    {
        await using var node = new Node();
        var made = new Dictionary<string, GeneratorKind>(StringComparer.Ordinal);
        foreach (var kind in GeneratorCatalog.All)
            made[await node.Ok($"ADD generator {{\"name\":\"One\",\"kind\":\"{kind.Id}\"}}")] = kind;
        await Node.Until(() => made.Keys.All(id => node.Main.Play.Generators.Any(g => g.Id == id)), "the generators");

        var project = node.Engine.Store.Project;
        foreach (var (id, kind) in made)
        {
            var entity = ModTargets.Find(project, id)!;
            var binds = kind.Params.Where(p => ModTargets.TryParam(project, entity, p.Name, null, out _, out _, out _)).Select(p => "gen.mod." + p.Name);
            var menu = node.Main.ExtrasFor(node.Main.Play.Generators.Single(g => g.Id == id)).SingleOrDefault(a => a.Id == "gen.mod");
            Assert.Equal(binds, menu is null ? [] : menu.Children.Where(c => c.HasChildren).Select(c => c.Id));
        }
    }

    [AvaloniaFact]
    public async Task EveryEntryOfASequenceANodeImportedSendsALineTheEngineTakes()
    {
        Assert.SkipUnless(MediaBackend.FfmpegReady(out var why), why);
        var folder = Directory.CreateTempSubdirectory("playmap-menus-");
        try
        {
            var pictures = Directory.CreateDirectory(Path.Combine(folder.FullName, "grey")).FullName;
            for (var i = 0; i < 4; i++)
                await File.WriteAllBytesAsync(Path.Combine(pictures, $"g_{i}.png"), PngWriter.Gray8(new byte[32 * 18], 32, 18), Ct);
            var home = new NodeHome(Path.Combine(folder.FullName, "node"));
            await using var media = new MediaBackend(home, NullLogger.Instance);
            // Jobs are queued and never run: what is asked here is whether the node takes the line.
            await using var optimise = new OptimiseService(home, OptimiseNodeSettings.Default with { Role = "never", MinFreeGb = 0 }, NullLogger.Instance);
            await using var node = new Node(EngineServices.ForTests(new ManualClock(5_000_000_000)) with { Media = media, Optimise = optimise, ProjectFolder = folder.FullName });
            media.Attach(node.Engine);
            optimise.Attach(node.Engine);

            await node.Ok($"MEDIA IMPORT {WireGrammar.Quote(pictures)} Titles");
            await Node.Until(() => node.Main.Play.Media.Any(m => m.Name == "Titles" && Has(node.Main, m, "gen.rate")), "the import");
            IMenuTarget row = node.Main.Play.Media.Single(m => m.Name == "Titles");
            Assert.Equal("media", row.Kind);
            var entries = node.Main.ExtrasFor(row).Where(a => a.Id is "gen.rate" or "gen.optimise").SelectMany(a => a.Children).ToList();
            Assert.Equal(14, entries.Count);
            foreach (var entry in entries)
            {
                var reply = await node.Press(entry);
                Assert.True(reply.Ok, $"{entry.Verb} → {reply.Text}");
                // A job waiting for the same codec would answer the next entry instead of the item.
                if (entry.Verb.StartsWith("MEDIA OPTIMISE", StringComparison.Ordinal))
                    await node.Ok("MEDIA OPTIMISE CANCEL ALL");
            }
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }
}
