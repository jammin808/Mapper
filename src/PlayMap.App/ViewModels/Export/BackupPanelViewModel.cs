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

/// <summary>A playlist's backup files: every screen's file of every GO, what will be in them and what will not, how large they can be and where they
/// go, all before the press; and the sets there are, with what each is worth now.</summary>
public sealed class BackupPanelViewModel : ExportCheckPanel
{
    private Project? _project;
    private string _list = "", _kind = ExportFormat.Av1.Id;
    private IReadOnlyList<ExportChoice> _lists = [];
    private string? _cannot;

    /// <summary>What a second press is told of each set that is asked for or made, by its line.</summary>
    private Dictionary<string, string> _open = [];

    /// <param name="files">The other panel, which has the files asked for, whoever asked.</param>
    public BackupPanelViewModel(DeskSession session, ExportPanelViewModel files) : base(session)
    {
        ArgumentNullException.ThrowIfNull(files);
        Asked = files;
        Make = DeskAction.Send(session, "export.set", "Make the backup files", Line, isEnabled: () => _cannot is null, whyNot: () => _cannot).Look("media");
        Actions = [Make, Check, files.Files, files.StopAll];
    }

    public DeskAction Make { get; }

    public ExportPanelViewModel Asked { get; }

    public override IReadOnlyList<DeskAction> Actions { get; }

    /// <summary>The sets beside the show, one for each playlist that has one.</summary>
    public ObservableCollection<ExportSetCard> Sets { get; } = [];

    public bool HasSets => Sets.Count > 0;

    public IReadOnlyList<ExportChoice> Lists
    {
        get => _lists;
        private set => SetList(ref _lists, value, nameof(Lists), nameof(List));
    }

    /// <summary>A list made again lets go of its choice for a moment: no choice is no word of a person's.</summary>
    public ExportChoice? List
    {
        get => _lists.FirstOrDefault(l => l.Id == _list);
        set
        {
            if (value is null || value.Id == _list)
                return;
            Choose(value.Id);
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

    /// <summary>Opens on a playlist, as its set would be made with nothing typed.</summary>
    public void Choose(string list)
    {
        _list = list;
        Seconds = "";
        Raise(nameof(List));
        Ask();
    }

    /// <summary>The line a playlist's entry stands for.</summary>
    public static string LineFor(string list) => list.Length == 0 ? "EXPORT SHOW <playlist>" : ExportReport.ShowLine(list, ExportReport.UntilToldSeconds, ExportFormat.Av1.Id);

    protected override string Line() => _list.Length == 0 ? "EXPORT SHOW <playlist>"
        : ExportReport.ShowLine(_list, AsksSeconds && Typed is { } s ? s : ExportReport.UntilToldSeconds, _kind);

    protected override string CheckLine() => "EXPORT CHECK" + (_list.Length > 0 ? " " + VerbText.Word(_list) : "");

    protected override bool HasChoice => _list.Length > 0;

    public void OnProject(Project project)
    {
        ArgumentNullException.ThrowIfNull(project);
        _project = project;
        if (project.FindPlaylist(_list) is not { Items.IsEmpty: false })
            _list = project.Playlists.FirstOrDefault(l => !l.Items.IsEmpty)?.Id ?? "";
        Lists = [.. project.Playlists.Where(l => !l.Items.IsEmpty).Select(l => new ExportChoice(l.Id, l.Name))];
        Raise(nameof(List));
        Ask();
    }

    protected override void ReadBlock(JsonElement? export)
    {
        _open = export is { } e ? e.Arr("jobs").Where(j => !ExportStates.IsOver(j.Str("state"))).GroupBy(j => j.Str("line"), StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => ExportService.Asked(g.First().Str("name"), g.First().Str("id"), g.First().Str("state"), g.First().Long("frames"), g.First().Long("of")), StringComparer.Ordinal) : [];
        IReadOnlyList<JsonElement> sets = export is { } x ? [.. x.Arr("sets")] : [];
        for (var i = 0; i < sets.Count; i++)
        {
            // A set made again has another folder, and is the same playlist's.
            var id = sets[i].Str("playlist") is { Length: > 0 } list ? list : sets[i].Str("folder");
            var card = Sets.FirstOrDefault(s => s.Id == id) ?? new ExportSetCard(Session, id);
            if (i >= Sets.Count || !ReferenceEquals(Sets[i], card))
            {
                Sets.Remove(card);
                Sets.Insert(Math.Min(i, Sets.Count), card);
            }
            card.Read(sets[i], _open.GetValueOrDefault(sets[i].Str("line"), ""));
        }
        while (Sets.Count > sets.Count)
            Sets.RemoveAt(Sets.Count - 1);
        Raise(nameof(HasSets));
    }

    public override void RefreshActions()
    {
        foreach (var s in Sets)
            s.Actions.RefreshAll();
        base.RefreshActions();
    }

    protected override void Tell()
    {
        var said = _list.Length == 0 ? new Said("the show has no playlist to make files of")
            : Failed.Length > 0 ? new Said(Failed)
            : Answer is { } check && check.Obj("set") is { } set && _project is { } p ? Say(check, set, p)
            : new Said("reading what would be in the files");
        _cannot = said.Cannot ?? Held ?? _open.GetValueOrDefault(Line());
        (Why, AsksSeconds, SecondsHint) = (Refused ?? _cannot ?? "", said.AsksSeconds, said.AsksSeconds ? VerbText.Num(ExportReport.UntilToldSeconds) : "");
        (Holds, Leaves, Goes) = (said.Holds, said.Leaves, said.Goes);
        Actions.RefreshAll();
    }

    private sealed record Said(string? Cannot)
    {
        public bool AsksSeconds { get; init; }
        public IReadOnlyList<ExportLine> Holds { get; init; } = [];
        public IReadOnlyList<ExportLine> Leaves { get; init; } = [];
        public string Goes { get; init; } = "";
    }

    private Said Say(JsonElement check, JsonElement set, Project p)
    {
        var cues = set.Arr("cues").ToList();
        var waits = cues.Where(c => c.Bool("waits")).ToList();
        List<ExportLine> leaves = [.. Notes(set, true, "grey")];
        leaves.AddRange(check.Arr("notInFiles").Select(l => new ExportLine("grey", l.GetString() ?? "")));
        if (set.Str("refused") is { Length: > 0 } none)
            return new Said(none) { Leaves = leaves };
        var kind = ExportFormat.Find(_kind)!;
        var cannot = waits.Count > 0 && Seconds.Length > 0 && Typed is null ? $"the seconds are more than 0 and at most {VerbText.Num(MostSeconds)}"
            : set.Arr("formats").Where(f => f.Str("id") == _kind).Select(f => f.Str("refused")).FirstOrDefault(r => r.Length > 0);

        var rate = FrameRate.TryParse(check.Str("rate"), out var r) ? r : FrameRate.Fps60;
        var told = Typed ?? ExportReport.UntilToldSeconds;
        var (seconds, most, sound) = (0.0, 0.0, 0.0);
        foreach (var cue in cues)
        {
            var length = cue.Bool("waits") ? cue.Num("lead") + told : cue.Num("seconds");
            var frames = ExportPlan.Frames(rate, (long)(length * 1_000_000_000));
            seconds += length;
            most += frames * cue.Arr("outputs").Select(o => p.FindOutput(o.GetString() ?? "")).OfType<Output>().Sum(HapBytes);
            sound += cue.Str("sound").Length > 0 ? ExportSound.Bytes(rate, frames) : 0;
        }
        var files = set.Long("files");
        List<ExportLine> holds = [new ExportLine("green", $"{Of(set.Long("runs"), "cue")} on {Of(set.Long("outputs"), "screen")}: {Of(files, "file")}, {Length(seconds)} of show")];
        var heard = cues.Select(c => c.Str("sound")).Where(o => o.Length > 0).Distinct().Select(o => p.FindOutput(o)?.Name ?? o).ToList();
        holds.Add(heard.Count == 0 ? new ExportLine("grey", "No sound: nothing in them has any")
            : new ExportLine("green", $"The sound, in the files of {string.Join(" and of ", heard)} alone, or every player would sound at once"));
        if (waits.Count > 0)
            holds.Add(new ExportLine("amber", $"{string.Join(", ", waits.Select(c => Label(c.Str("from"))))}: {(waits.Count == 1 ? "it waits" : "they wait")} for a person in the show; a file has {Length(told)} of it, and jumps where a player loops it"));
        if (cues.Count > 1)
            holds.Add(new ExportLine("amber", ExportSheet.Fades));
        holds.AddRange(Notes(set, false, "amber"));
        var goes = (kind == ExportFormat.Av1 ? $"{Of(files, "video file")} (AV1, .mp4), at most about {Bytes(most * Av1Most + sound * Av1Sound)} together and most often far less"
                : $"{Of(files, "video file")} (HAP Q, .mov), {Bytes(most * HapLeast + sound)} to {Bytes(most + sound)} together by how much is in the pictures")
            + $", in a folder of their own in {Beside}, with {ExportSheet.FileName}: how to play them in Patterns or VLC. Files made of this playlist before are taken away once these are whole: a player made ready on them has to be made ready again.";
        return new Said(cannot) { AsksSeconds = waits.Count > 0, Holds = holds, Leaves = leaves, Goes = goes };
    }

    /// <summary>What the judge says of the set, each of its words once with the screens and the cues it is of.</summary>
    private static IEnumerable<ExportLine> Notes(JsonElement set, bool isOut, string light) =>
        set.Arr("without").Where(n => n.Bool("out") == isOut)
            .GroupBy(n => (Words: n.Str("words"), Cues: ExportSheet.OfCues([.. n.Arr("runs").Select(r => r.GetInt32())])))
            .Select(g => new ExportLine(light, $"{string.Join(", ", g.Select(n => n.Str("name")).Distinct())}{g.Key.Cues}: {g.Key.Words}"));

    private string Label(string item) => _project?.FindPlaylist(_list)?.Items.FirstOrDefault(i => i.Id == item)?.Label ?? item;

    private static string Of(long count, string what) => string.Create(CultureInfo.InvariantCulture, $"{count} {what}{(count == 1 ? "" : "s")}");
}
