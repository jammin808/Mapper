using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using PlayMap.App.Infrastructure;
using PlayMap.App.Link;
using PlayMap.App.State;
using PlayMap.Core.Effects;
using PlayMap.Core.Export;
using PlayMap.Core.Model;
using PlayMap.Core.Time;
using PlayMap.Engine.Export;
using PlayMap.Media.Export;

namespace PlayMap.App.ViewModels.Export;

/// <summary>One output as a file: which output, what plays on it, what will be in the file and what will not, and the files asked for, a playlist's
/// backup files among them.</summary>
public sealed class ExportPanelViewModel : ExportCheckPanel
{
    private const string AsItStands = "What it shows, as it stands";

    private Project? _project;
    private string _waits = "";
    private string _output = "", _list = "", _from = "", _kind = ExportFormat.HapQ.Id;
    private IReadOnlyList<ExportChoice> _outputs = [], _shows = [], _runs = [];
    private readonly Dictionary<(string Kind, string Id), (string Output, string List)> _pairs = [];
    private string? _cannot;
    private Dictionary<string, string> _states = [];

    /// <param name="backup">Opens the other panel on a playlist.</param>
    public ExportPanelViewModel(DeskSession session, Action<string> backup) : base(session)
    {
        ArgumentNullException.ThrowIfNull(backup);
        Make = DeskAction.Send(session, "export.make", "Make the file", Line, isEnabled: () => _cannot is null, whyNot: () => _cannot).Look("media");
        Files = DeskAction.Run(session, "export.jobs", "Say how the files are coming", TellAsync, () => "EXPORT JOBS").Look("info");
        StopAll = DeskAction.Send(session, "export.stopAll", "Stop every one of them", () => "EXPORT CANCEL ALL",
            isEnabled: () => _states.Values.Any(s => s == ExportStates.Failed || !ExportStates.IsOver(s)), whyNot: () => "no file is being made").Look("stop");
        Whole = DeskAction.Run(session, "export.backup", "Make backup files…", _ =>
        {
            backup(ListOfAll);
            return Task.CompletedTask;
        }, () => BackupPanelViewModel.LineFor(ListOfAll), isEnabled: () => ListOfAll.Length > 0).Look("media");
        Actions = [Make, Whole, Check, Files, StopAll];
    }

    public DeskAction Make { get; }

    /// <summary>The door to the whole show's files: the playlist chosen, or the show's first where none is.</summary>
    public DeskAction Whole { get; }

    private string ListOfAll => _list.Length > 0 ? _list : _project?.Playlists.FirstOrDefault(l => !l.Items.IsEmpty)?.Id ?? "";

    public DeskAction Files { get; }

    public DeskAction StopAll { get; }

    public override IReadOnlyList<DeskAction> Actions { get; }

    public ObservableCollection<ExportJobRow> Jobs { get; } = [];

    public bool HasJobs => Jobs.Count > 0;

    /// <summary>What the export waits for just now; "" when it does not.</summary>
    public string Waits
    {
        get => _waits;
        private set => Set(ref _waits, value);
    }

    public IReadOnlyList<ExportChoice> Outputs
    {
        get => _outputs;
        private set => SetList(ref _outputs, value, nameof(Outputs), nameof(Output));
    }

    /// <summary>A list made again lets go of its choice for a moment: no choice is no word of a person's.</summary>
    public ExportChoice? Output
    {
        get => _outputs.FirstOrDefault(o => o.Id == _output);
        set
        {
            if (value is null || value.Id == _output)
                return;
            _output = value.Id;
            Raise(nameof(Output));
            Tell();
        }
    }

    /// <summary>What plays on the output: as it stands, or one of the show's playlists.</summary>
    public IReadOnlyList<ExportChoice> Shows
    {
        get => _shows;
        private set => SetList(ref _shows, value, nameof(Shows), nameof(Show));
    }

    public ExportChoice? Show
    {
        get => _shows.FirstOrDefault(s => s.Id == _list);
        set
        {
            if (value is null || value.Id == _list)
                return;
            (_list, _from) = (value.Id, "");
            Seconds = "";
            Raise(nameof(Show));
            Ask();
        }
    }

    /// <summary>The playlist's runs: what each GO of a person plays until the list waits again.</summary>
    public IReadOnlyList<ExportChoice> Runs
    {
        get => _runs;
        private set => SetList(ref _runs, value, nameof(Runs), nameof(HasRuns), nameof(Run));
    }

    public bool HasRuns => _runs.Count > 0;

    public ExportChoice? Run
    {
        get => _runs.FirstOrDefault(r => r.Id == _from);
        set
        {
            if (value is null || value.Id == _from)
                return;
            _from = value.Id;
            Seconds = "";
            Raise(nameof(Run));
            Tell();
        }
    }

    public ExportChoice? Kind
    {
        get => Kinds.FirstOrDefault(k => k.Id == _kind);
        set
        {
            if (value is null || value.Id == _kind)
                return;
            _kind = value.Id;
            Raise(nameof(Kind));
            Tell();
        }
    }

    /// <summary>Chooses the output a person came from, with what it shows, or the playlist, with an output that shows it.</summary>
    public void Choose(string kind, string id)
    {
        if (_project is not { } p)
            return;
        (_output, _list) = Pair(p, kind, id);
        _from = "";
        Seconds = "";
        Offer(p);
        Raise(nameof(Output), nameof(Show));
        Ask();
    }

    /// <summary>The line an object's entry stands for: what the panel would send once it is open on that object.</summary>
    public string LineFor(string kind, string id)
    {
        var (output, list) = _project is { } p ? Pair(p, kind, id) : ("", "");
        return LineOf(output, list, "", null, ExportFormat.HapQ.Id);
    }

    private (string Output, string List) Pair(Project p, string kind, string id)
    {
        if (_pairs.TryGetValue((kind, id), out var kept))
            return kept;
        var pair = kind == "output" ? (id, p.FindOutput(id) is { } o ? p.Playlists.FirstOrDefault(l => Plays(p, o, l))?.Id ?? "" : "")
            : ((p.FindPlaylist(id) is { } list ? p.Outputs.Where(x => Plays(p, x, list)).OrderByDescending(x => x.Enabled).FirstOrDefault() : null)?.Id
                ?? p.Outputs.FirstOrDefault()?.Id ?? "", id);
        return _pairs[(kind, id)] = pair;
    }

    private static bool Plays(Project p, Output o, Playlist list) =>
        ExportJudge.Judge(p, o, new Dictionary<string, ImmutableArray<PlaylistItem>> { [list.Id] = list.Items }, _ => null, _ => false).Plays;

    private static string LineOf(string output, string list, string from, double? seconds, string kind) =>
        "EXPORT OUTPUT " + (output.Length > 0 ? VerbText.Word(output) : "<output>") + (list.Length > 0 ? " PLAYLIST " + VerbText.Word(list) : "")
            + (list.Length > 0 && from.Length > 0 ? " FROM " + VerbText.Word(from) : "") + (seconds is { } s ? " SECONDS " + VerbText.Num(s) : "") + (kind == ExportFormat.HapQ.Id ? "" : " TO " + kind);

    protected override string Line() => LineOf(_output, _list, _from, AsksSeconds ? Typed : null, _kind);

    protected override string CheckLine() => "EXPORT CHECK" + (_list.Length > 0 ? " " + VerbText.Word(_list) : "");

    protected override bool HasChoice => _output.Length > 0;

    public void OnProject(Project project)
    {
        ArgumentNullException.ThrowIfNull(project);
        _project = project;
        _pairs.Clear();
        if (project.FindOutput(_output) is null)
            _output = project.Outputs.FirstOrDefault()?.Id ?? "";
        if (_list.Length > 0 && project.FindPlaylist(_list) is not { Items.IsEmpty: false })
            _list = "";
        Offer(project);
        Ask();
    }

    private void Offer(Project p)
    {
        Outputs = [.. p.Outputs.Select(o => new ExportChoice(o.Id, o.Name))];
        Shows = [new ExportChoice("", AsItStands), .. p.Playlists.Where(l => !l.Items.IsEmpty).Select(l => new ExportChoice(l.Id, "The playlist " + l.Name))];
    }

    protected override void ReadBlock(JsonElement? export)
    {
        Waits = export is { } e && e.Str("state") is "waits" or ExportStates.Held ? export.Value.Str("words") : "";
        ReadJobs(export is { } x ? [.. x.Arr("jobs")] : []);
    }

    private void ReadJobs(IReadOnlyList<JsonElement> jobs)
    {
        for (var i = 0; i < jobs.Count; i++)
        {
            var id = jobs[i].Str("id");
            var row = Jobs.FirstOrDefault(j => j.Id == id) ?? new ExportJobRow(Session, id);
            if (i >= Jobs.Count || !ReferenceEquals(Jobs[i], row))
            {
                Jobs.Remove(row);
                Jobs.Insert(Math.Min(i, Jobs.Count), row);
            }
            row.Read(jobs[i]);
        }
        while (Jobs.Count > jobs.Count)
            Jobs.RemoveAt(Jobs.Count - 1);
        // How a file seen on its way ended is said once, whoever asked for it; never what a link's first STATE already held.
        var known = Epoch == Session.LinkEpoch ? _states : [];
        _states = Jobs.ToDictionary(j => j.Id, j => j.State, StringComparer.Ordinal);
        foreach (var j in Jobs)
        {
            if (known.TryGetValue(j.Id, out var was) && !ExportStates.IsOver(was) && j.State is ExportStates.Done or ExportStates.Failed)
                Session.Notify(j.State == ExportStates.Failed ? ToastKind.Refused : j.Note.Length > 0 ? ToastKind.Info : ToastKind.Done, $"{j.Title}: {j.Ended}", "EXPORT JOBS");
        }
        Raise(nameof(HasJobs));
    }

    public override void RefreshActions()
    {
        foreach (var j in Jobs)
            j.Actions.RefreshAll();
        base.RefreshActions();
    }

    protected override void Tell()
    {
        var said = _project?.FindOutput(_output) is not { } output ? new Said("the show has no output")
            : Failed.Length > 0 ? new Said(Failed)
            : Answer is { } check ? Say(check, output)
            : new Said("reading what would be in the file");
        _cannot = said.Cannot ?? Held;
        (Why, Runs, AsksSeconds, SecondsHint) = (Refused ?? _cannot ?? "", said.Runs, said.AsksSeconds, said.Hint);
        (Holds, Leaves, Goes) = (said.Holds, said.Leaves, said.Goes);
        Actions.RefreshAll();
    }

    private sealed record Said(string? Cannot)
    {
        public IReadOnlyList<ExportChoice> Runs { get; init; } = [];
        public bool AsksSeconds { get; init; }
        public string Hint { get; init; } = "";
        public IReadOnlyList<ExportLine> Holds { get; init; } = [];
        public IReadOnlyList<ExportLine> Leaves { get; init; } = [];
        public string Goes { get; init; } = "";
    }

    private Said Say(JsonElement check, Output output)
    {
        var runs = check.Arr("runs").ToList();
        var run = runs[Math.Max(0, runs.FindIndex(r => r.Str("from") == _from))];
        _from = run.Str("from");
        var told = run.Str("ends") == "told";
        var given = run.Num("seconds", -1);
        var lead = run.Num("lead");
        var said = new Said((string?)null)
        {
            Runs = _list.Length > 0 ? [.. runs.Select(r => new ExportChoice(r.Str("from"), RunLabel(r)))] : [],
            AsksSeconds = told,
            Hint = told && given >= 0 ? VerbText.Num(given - lead) : "",
        };

        var node = check.Arr("outputs").FirstOrDefault(o => o.Str("id") == output.Id);
        var refused = node.ValueKind != JsonValueKind.Object ? "the node does not know it"
            : node.Str("refused") is { Length: > 0 } whole ? whole
            : run.Arr("without").Where(o => o.Str("id") == output.Id).Select(o => o.Str("words")).FirstOrDefault("");
        if (refused.Length > 0)
        {
            // As it stands no playlist runs: one that this output shows is a person's to choose.
            var shown = _list.Length == 0 && output.Enabled ? _project?.FindPlaylist(Pair(_project, "output", output.Id).List) : null;
            return said with { Cannot = shown is null ? $"{output.Name}: {refused}" : $"{output.Name} shows the playlist {shown.Name}: choose it under What plays" };
        }

        var typed = told ? Typed : null;
        var last = ItemName(run.Arr("items").Select(i => i.GetString()).LastOrDefault());
        var cannot = !told || typed is not null ? null
            : Seconds.Length > 0 ? $"the seconds are more than 0 and at most {VerbText.Num(MostSeconds)}"
            : given < 0 ? $"{last} plays until a person's next GO: say how many seconds of it to make"
            : null;
        var kind = ExportFormat.Find(_kind)!;
        cannot ??= check.Arr("formats").Where(f => f.Str("id") == _kind).Select(f => f.Str("refused")).FirstOrDefault("") is { Length: > 0 } without ? without
            : node.Arr("formats").Where(f => f.Str("id") == _kind).Select(f => f.Str("refused")).FirstOrDefault("") is { Length: > 0 } size ? $"{output.Name}: {size}"
            : null;
        List<ExportLine> holds = [];
        var goes = "";
        var heard = run.Bool("sound");
        if (cannot is null)
        {
            var rate = check.Str("rate");
            var seconds = typed is { } t ? lead + t : given;
            var frames = typed is null ? run.Long("frames") : ExportPlan.Frames(FrameRate.TryParse(rate, out var r) ? r : FrameRate.Fps60, (long)(seconds * 1_000_000_000));
            holds.Add(new ExportLine("green", string.Create(CultureInfo.InvariantCulture, $"{Length(seconds)}: {frames} pictures of {output.Width} × {output.Height}, {rate} a second")));
            var most = frames * HapBytes(output);
            var sound = heard ? ExportSound.Bytes(FrameRate.TryParse(rate, out var at) ? at : FrameRate.Fps60, frames) : 0;
            goes = (kind == ExportFormat.Av1
                ? $"One video file (AV1, .mp4, which Windows' own player plays only with an extension from its store), at most about {Bytes(most * Av1Most + sound * Av1Sound)} and most often far less"
                : $"One video file (HAP Q, .mov, which Windows' own player does not play), {Bytes(most * HapLeast + sound)} to {Bytes(most + sound)} by how much is in the picture")
                + $", in the folder {Beside}.";
        }
        var notes = node.Arr("notes").Where(n => n.Arr("runs").Select(r => r.GetString()).ToList() is { } of && (of.Count == 0 || of.Contains(_from))).ToList();
        holds.Add(notes.Any(n => n.Bool("out")) ? new ExportLine("amber", "This output's warp, blend, masks, colour and effects, but for what is not in the file")
            : new ExportLine("green", "All this output is sent: its warp, blend, masks, colour and effects"));
        var words = run.Str("words").Split("; it cuts to ", 2);
        holds.Add(new ExportLine("green", !told ? "It " + words[0]
            : _list.Length == 0 ? "What the output shows now, as it stands"
            : $"{last}, which plays until a person's next GO" + (typed is not null || given >= 0 ? $": {Length(typed ?? given - lead)} of it" : "")));
        if (words.Length > 1)
            holds.Add(new ExportLine("amber", "It cuts to " + words[1]));
        if (heard)
            holds.Add(new ExportLine("green", "The sound of each item, at the item's own volume"));
        holds.AddRange(notes.Where(n => !n.Bool("out")).Select(n => new ExportLine("amber", n.Str("words"))));

        List<ExportLine> leaves = heard ? [] : [new ExportLine("grey", "Sound: the file is silent")];
        leaves.AddRange(notes.Where(n => n.Bool("out")).Select(n => new ExportLine("grey", n.Str("words"))));
        if (notes.Any(n => n.Bool("out")))
            leaves.Add(new ExportLine("grey", "Where a picture is left out, the file is black"));
        leaves.AddRange(check.Arr("notInFiles").Select(l => l.GetString() ?? "").Where(l => heard || l != ExportJudge.OwnLevels).Select(l => new ExportLine("grey", l)));
        return said with { Cannot = cannot, Holds = holds, Leaves = leaves, Goes = goes };
    }

    private string RunLabel(JsonElement run)
    {
        var items = run.Arr("items").Select(i => ItemName(i.GetString())).ToList();
        return (items.Count > 3 ? $"{items[0]} … {items[^1]} ({items.Count} items)" : string.Join(" → ", items))
            + (run.Num("seconds", -1) is >= 0 and var s ? " · " + Length(s) : " · until told");
    }

    private string ItemName(string? id) => _project?.FindPlaylist(_list)?.Items.FirstOrDefault(i => i.Id == id)?.Label ?? id ?? "It";

    private async Task TellAsync(CancellationToken ct)
    {
        var reply = await Session.SendAsync("EXPORT JOBS", ct);
        if (reply.Ok && Parse(reply.Text).Item1 is { } jobs)
            Session.Notify(ToastKind.Info, jobs.Str("words") is { Length: > 0 } words ? $"{jobs.Str("name")}: {words}" : "No file is being made", "EXPORT JOBS");
    }
}
