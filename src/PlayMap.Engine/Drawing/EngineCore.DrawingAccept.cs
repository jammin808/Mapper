using System.Collections.Immutable;
using PlayMap.Core.Drawing;
using PlayMap.Core.Geometry;
using PlayMap.Core.Model;
using PlayMap.Core.Site;
using PlayMap.Core.Wire;
using PlayMap.Engine.Site;

namespace PlayMap.Engine;

/// <summary>DRAWING ACCEPT. The lane settles what the line takes and answers accepted; a worker opens the file once, which others may read
/// meanwhile and not write, finds it to be the one that was read, makes a mesh of each piece and writes it beside the project; the lane then
/// adds a mesh and a surface each as one edit, which one UNDO takes back. What is on the stage is never changed by it. Any other end — the
/// show armed, a DISCARD, another project, folder or site — leaves neither a file nor a surface, and the proposal as it was.</summary>
public sealed partial class EngineCore
{
    /// <summary>How many of the things to know about what was taken in are said in one line.</summary>
    private const int DrawingWordsMost = 6;

    /// <summary>A piece made and written, waiting for its ids.</summary>
    private sealed record MadePiece(TakenPiece Piece, DrawnFacts Facts, MeshAsset Mesh, IReadOnlyList<string> Said);

    /// <summary>What an accept was asked and where: the edit is refused when any of it is another by then.</summary>
    private sealed record DrawingAccepted(DrawingView View, DrawingProposal Proposal, DrawingTake Take, DrawingPlan Plan, SiteFrame Site, string Folder);

    private CommandReply DrawingAccept(VerbCall call)
    {
        var held = LaneSlice.Start();
        if (call.Args.Count < 2)
            return CommandReply.Fail(DrawingTake.Usage);
        if (DrawingRefused(call) is { } refused)
            return CommandReply.Fail(refused);
        if (Drawing is { State: "reading" or "accepting" })
            return CommandReply.Fail(DrawingRunning());
        if (ProposalNow(out var proposal) is { } none)
            return CommandReply.Fail(none);
        if (!string.Equals(call.Args[0], proposal!.Mark, StringComparison.OrdinalIgnoreCase))
            return CommandReply.Fail($"the proposal is now {proposal.Mark} ({proposal.File}) — DRAWING LIST");
        var plan = PlanOf(proposal);
        if (DrawingTake.Of(plan, [.. call.Args.Skip(1)], out var why) is not { } take)
            return CommandReply.Fail(why);
        if (ProjectFolderForFiles is not { } folder)
            return CommandReply.Fail("the project has no folder yet — PROJECT SAVE it first: the drawing's meshes are written beside it");
        if (StageHeld() is { } locked)
            return CommandReply.Fail(locked);
        var project = Store.Project;
        var words = $"taking {Surfaces(take.Pieces.Length)} in from {proposal.File}";
        var view = Drawing! with { State = "accepting", Progress = 0, Words = words, Added = "" };
        if (BeginDrawing(project.Id, _ => view) is not { } run)
            return CommandReply.Fail(DrawingRunning());
        var asked = new DrawingAccepted(view, proposal, take, plan, project.Stage.Site, folder);
        StartDrawing(run, r => AcceptDrawing(r, asked, call.Session));
        var payload = JsonOut(w =>
        {
            w.WriteStartObject();
            w.WriteString("stage", "accepted");
            w.WriteString("file", proposal.File);
            w.WriteNumber("surfaces", take.Pieces.Length);
            w.WriteString("effect", words);
            w.WriteEndObject();
        });
        NoteDrawingSlice(held);
        return CommandReply.Success(payload, words) with { Applied = false };
    }

    private static string Surfaces(int n) => string.Create(SiteInv, $"{n} {(n == 1 ? "surface" : "surfaces")}");

    /// <summary>The worker of ACCEPT: the meshes, then the edit on the lane; the files go with any other end.</summary>
    private async Task<Func<DrawingView, DrawingView?>> AcceptDrawing(DrawingRun run, DrawingAccepted asked, SessionInfo session)
    {
        var written = new List<string>();
        var done = "";
        string why;
        try
        {
            var made = MakePieces(run, asked, written);
            (done, why) = await EditOnLaneAsync(run, () => ApplyDrawing(run, asked, made, session)).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            why = run.Why;
        }
        catch (OutOfMemoryException)
        {
            why = "it is too large for this machine's memory";
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            why = Sayable(ex.Message, asked.View.Path, asked.Folder);
        }
        if (why.Length == 0)
            return v => v with { State = "ready", Progress = 1, Words = done };
        var left = RemoveWritten(asked.Folder, written);
        if (!Stopping)
            Journal.Add("refused", $"nothing was taken in from {asked.Proposal.File}: {why}{left}", session.ClientName, "DRAWING ACCEPT " + asked.Proposal.Mark, false);
        return v => v with { State = "ready", Progress = 1, Words = "nothing was taken in: " + why };
    }

    /// <summary>Each piece as a mesh beside the project, one in memory at a time, from the one file whose bytes were read before.</summary>
    private List<MadePiece> MakePieces(DrawingRun run, DrawingAccepted asked, List<string> written)
    {
        var file = asked.Proposal.File;
        using var stream = OpenDrawing(asked.View.Path);
        if (!string.Equals(DrawingProposal.HashOf(stream, file, null, run.Token), asked.Proposal.Hash, StringComparison.Ordinal))
            throw new FormatException($"{file} has changed since it was read — DRAWING READ again");
        using var archive = MvrArchive.Open(stream, file, null, run.Token);
        var shapes = new DrawingShapes(archive);
        var made = new List<MadePiece>();
        var pieces = asked.Take.Pieces;
        for (var i = 0; i < pieces.Length; i++)
        {
            run.Look();
            run.Token.ThrowIfCancellationRequested();
            DrawingStepForTests?.Invoke(string.Create(SiteInv, $"piece {i + 1}"));
            var piece = pieces[i];
            DrawnMesh drawn;
            try
            {
                drawn = shapes.Build([.. piece.Rows.SelectMany(r => r.Shapes)], piece.IsLayer ? UvFit.Contain : UvFit.Stretch, null, run.Token);
            }
            catch (FormatException ex) when (ex is not DrawingRefusedException)
            {
                throw new FormatException($"'{piece.Name}': {ex.Message}", ex);
            }
            run.Look();
            run.Token.ThrowIfCancellationRequested();
            var relative = SurveyImporter.Fresh(asked.Folder, asked.Plan.MeshPath(string.Create(SiteInv, $"{(piece.IsLayer ? "layer-" : "")}{piece.Rows[0].Number}-{SurveyImporter.Slug(piece.Name, "piece")}")), ".ply");
            // Named before it is written: a write that fails half way leaves nothing either.
            written.Add(relative);
            var hash = SurveyImporter.Write(asked.Folder, relative, s => MeshIO.WritePly(s, drawn.Mesh));
            made.Add(new MadePiece(piece, drawn.Facts, new MeshAsset("", piece.Name, MeshOrigin.Imported, relative, hash, "", ParamSet.Empty, drawn.Mesh.VertexCount, drawn.Mesh.TriangleCount),
                [.. drawn.Words.Select(w => $"'{piece.Name}': {w}")]));
            var progress = (double)(i + 1) / pieces.Length;
            SetDrawing(v => v with { Progress = progress }, shown: (i + 1) % (pieces.Length / 50 + 1) == 0);
        }
        return made;
    }

    /// <summary>Waits for an edit on the lane; a lane that stops drops what is queued on it, so once the node is stopping it is waited for
    /// a short while only.</summary>
    private async Task<(string Done, string Why)> EditOnLaneAsync(DrawingRun run, Func<(string Done, string Why)> edit)
    {
        const string Stopped = "the node is stopping";
        try
        {
            var apply = _lane.RunAsync(edit);
            var waited = 0;
            while (!apply.IsCompleted)
            {
                await Task.WhenAny(apply, Task.Delay(100, CancellationToken.None)).ConfigureAwait(false);
                if (!apply.IsCompleted && Stopping && ++waited >= 20)
                    return ("", Stopped);
            }
            return await apply.ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
            return ("", run.Why.Length > 0 ? run.Why : Stopped);
        }
    }

    /// <summary>On the lane: a mesh and a surface for each piece, added as one edit; what is there is not touched. Answers what was done, or
    /// why nothing was.</summary>
    private (string Done, string Why) ApplyDrawing(DrawingRun run, DrawingAccepted asked, List<MadePiece> made, SessionInfo session)
    {
        var held = LaneSlice.Start();
        try
        {
            // The last look, where no arm can come between it and the edit; a stop asked for after it has nothing left to stop.
            run.Look();
            if (!run.Settle())
                return ("", run.Why);
            var file = asked.Proposal.File;
            var (hidden, first) = (false, "");
            var r = Store.Apply($"{Surfaces(made.Count)} from {file}", p =>
            {
                if (p.Id != asked.View.ProjectId)
                    throw new EditRefusedException("another project was opened meanwhile");
                if (!string.Equals(ProjectFolderForFiles, asked.Folder, StringComparison.Ordinal))
                    throw new EditRefusedException("the project was saved into another folder meanwhile, and the meshes are beside the old one — send the line again");
                if (p.Stage.Site != asked.Site)
                    throw new EditRefusedException("the site changed meanwhile — send the line again");
                // On the stage the line was judged by, none of them is here: only another is looked through, piece by piece.
                if (!asked.Plan.TellsOf(p))
                {
                    var here = p.Stage.Surfaces.Where(s => s.Drawing is not null).SelectMany(s => s.Drawing!.Pieces.Prepend(s.Drawing.Uuid)).ToHashSet(StringComparer.OrdinalIgnoreCase);
                    if (made.Find(m => here.Contains(m.Piece.Uuid) || m.Piece.Rows.Any(row => here.Contains(row.Uuid))) is { } already)
                        throw new EditRefusedException($"'{already.Piece.Name}' came onto the stage meanwhile — DRAWING LIST");
                }
                // An empty surface is black: on a stage that shows one, a new one could stand before a picture that is on the air.
                hidden = p.Stage.Surfaces.Any(s => s.Visible);
                var taken = new HashSet<string>(p.AllIds(), StringComparer.Ordinal);
                string Id(string prefix)
                {
                    var id = Ids.New(prefix);
                    while (!taken.Add(id))
                        id = Ids.New(prefix);
                    return id;
                }
                var meshes = ImmutableArray.CreateBuilder<MeshAsset>(made.Count);
                var surfaces = ImmutableArray.CreateBuilder<Surface>(made.Count);
                foreach (var m in made)
                {
                    var mesh = m.Mesh with { Id = Id(Ids.Mesh) };
                    var at = asked.Plan.PlaceOf(m.Facts.Pivot);
                    var from = new DrawnFrom(m.Piece.Uuid, file, m.Facts.Triangles, m.Facts.Size, m.Facts.AreaM2, m.Facts.Middle, m.Facts.Pivot, at) { Pieces = m.Piece.IsLayer ? [.. m.Piece.Rows.Select(r => r.Uuid)] : [] };
                    meshes.Add(mesh);
                    surfaces.Add(DrawnSurface(Id(Ids.Surface), m.Piece.Name, mesh.Id, at, !hidden, m.Piece.IsScreen ? "screen" : "drawing", from));
                }
                first = surfaces[0].Id;
                return p.WithStage(st => st with
                {
                    Meshes = st.Meshes.AddRange(meshes),
                    Surfaces = st.Surfaces.AddRange(surfaces),
                    Drawings = asked.Plan.Keep(st.Drawings, made.Select(m => m.Piece)),
                });
            });
            if (!r.Changed)
                return ("", r.Effect);
            SetDrawing(v => v with { Added = first }, shown: false);
            var words = $"{Surfaces(made.Count)} added" + (hidden ? $", hidden: this stage is in use, and an empty surface is black — SURFACE SHOW {first} ON{(made.Count > 1 ? " shows the first" : "")}" : "")
                + string.Concat(asked.Take.Words.Concat(made.SelectMany(m => m.Said)).Take(DrawingWordsMost).Select(s => "; " + s));
            Journal.Add("verb", $"{words} (from {file}, {asked.Proposal.Mark})", session.ClientName, "DRAWING ACCEPT " + asked.Proposal.Mark, true);
            return (words, "");
        }
        finally
        {
            NoteDrawingSlice(held);
        }
    }

    /// <summary>The files an accept that was not applied wrote, which nothing names, are removed; answers what could not be.</summary>
    private static string RemoveWritten(string folder, List<string> written)
    {
        var left = "";
        foreach (var relative in written)
        {
            try
            {
                File.Delete(Path.Combine(folder, relative));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                left += $" ({relative} is left beside the project)";
            }
        }
        return left;
    }
}
