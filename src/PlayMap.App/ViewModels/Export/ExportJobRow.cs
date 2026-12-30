using System.Globalization;
using System.Text.Json;
using PlayMap.App.Infrastructure;
using PlayMap.App.Link;
using PlayMap.App.State;
using PlayMap.Engine.Export;

namespace PlayMap.App.ViewModels.Export;

/// <summary>A file asked for, as STATE says it: how it goes, and what a person can still do about it.</summary>
public sealed class ExportJobRow : ObservableObject, IMenuTarget
{
    private string _state = "", _line = "", _title = "", _value = "", _words = "", _file = "", _said = "";

    public ExportJobRow(DeskSession session, string id)
    {
        Id = id;
        Stop = DeskAction.Send(session, "export.stop", "Stop", () => "EXPORT CANCEL " + VerbText.Word(id),
            () => _state == ExportStates.Failed ? "Take it off the list" : "Stop this one", isEnabled: () => _state == ExportStates.Failed || !ExportStates.IsOver(_state),
            whyNot: () => "it has ended").Look("stop");
        Again = DeskAction.Send(session, "export.again", "Make it again", () => _line, isEnabled: () => ExportStates.IsOver(_state),
            whyNot: () => "it has not ended yet").Look("redo");
        Actions = [Stop, Again];
    }

    public string Id { get; }

    public string Kind => "export";

    public DeskAction Stop { get; }

    public DeskAction Again { get; }

    public IReadOnlyList<DeskAction> Actions { get; }

    IReadOnlyList<DeskAction> IMenuTarget.MenuActions => Actions;

    public string State
    {
        get => _state;
        private set
        {
            if (Set(ref _state, value))
                Raise(nameof(Light), nameof(CanStop), nameof(CanRepeat));
        }
    }

    public string Light => _state switch
    {
        ExportStates.Done => Note.Length > 0 ? "amber" : "green",
        ExportStates.Drawing => "info",
        ExportStates.Queued or ExportStates.Held => "amber",
        ExportStates.Failed => "red",
        _ => "grey",
    };

    /// <summary>What is weaker in a finished file; "" when nothing is.</summary>
    public string Note { get; private set; } = "";

    /// <summary>How it ended, what is weak in it first.</summary>
    public string Ended => Note.Length > 0 ? $"{Note}, in {_file}" : _words;

    /// <summary>What there is to say of the files of a set, a line each; "" when there is nothing, or one file.</summary>
    public string Said
    {
        get => _said;
        private set
        {
            if (Set(ref _said, value))
                Raise(nameof(HasSaid));
        }
    }

    public bool HasSaid => _said.Length > 0;

    public bool CanStop => Stop.IsEnabled;

    public bool CanRepeat => _state == ExportStates.Failed;

    public string Title
    {
        get => _title;
        private set => Set(ref _title, value);
    }

    /// <summary>"42 % · 3 min left".</summary>
    public string Value
    {
        get => _value;
        private set => Set(ref _value, value);
    }

    public string Words
    {
        get => _words;
        private set => Set(ref _words, value);
    }

    public void Read(JsonElement job)
    {
        (_line, _file, Note) = (job.Str("line"), job.Str("file"), job.Str("note"));
        State = job.Str("state");
        Title = job.Str("name");
        Words = job.Str("words") is { Length: > 0 } words ? words : "waits for its turn";
        Said = string.Join('\n', job.Arr("said").Select(s => s.GetString()));
        var of = job.Long("of");
        var files = job.Long("files", 1);
        Value = ExportStates.IsOver(_state) || of <= 0 ? ""
            : (100 * job.Long("frames") / of).ToString(CultureInfo.InvariantCulture) + " %"
                + (job.Num("leftS", -1) is >= 0 and var left ? " · " + ExportPanelViewModel.Length(left) + " left" : "")
                + (files > 1 ? string.Create(CultureInfo.InvariantCulture, $" · {job.Long("made")} of {files} files") : "");
        Actions.RefreshAll();
    }
}
