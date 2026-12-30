using System.Globalization;
using System.Text.Json;
using PlayMap.App.Infrastructure;
using PlayMap.App.Link;
using PlayMap.App.State;
using PlayMap.Core.Export;

namespace PlayMap.App.ViewModels.Export;

/// <summary>A playlist's backup files as STATE says them: whether they are the show's as it is, and the press that makes them again.</summary>
public sealed class ExportSetCard : ObservableObject, IMenuTarget
{
    private string _state = "", _line = "", _title = "", _words = "", _place = "", _open = "";

    public ExportSetCard(DeskSession session, string id)
    {
        Id = id;
        Again = DeskAction.Send(session, "export.setAgain", "Make them again", () => _line.Length > 0 ? _line : null, isEnabled: () => _line.Length > 0 && _open.Length == 0,
            whyNot: () => _open.Length > 0 ? _open : "the playlist they were made of is not in the show").Look("redo");
        Actions = [Again];
    }

    public string Id { get; }

    public string Kind => "backup";

    public DeskAction Again { get; }

    public IReadOnlyList<DeskAction> Actions { get; }

    IReadOnlyList<DeskAction> IMenuTarget.MenuActions => Actions;

    /// <summary>"current", "stale", "missing", "changed", "unknown" or "unreadable", as the node says it.</summary>
    public string State
    {
        get => _state;
        private set
        {
            if (Set(ref _state, value))
                Raise(nameof(Light), nameof(IsOld));
        }
    }

    /// <summary>Never red: a show opens without its spare files.</summary>
    public string Light => _state == "current" ? "green" : "amber";

    /// <summary>It is worth the press.</summary>
    public bool IsOld => _state != "current";

    public string Title
    {
        get => _title;
        private set => Set(ref _title, value);
    }

    public string Words
    {
        get => _words;
        private set => Set(ref _words, value);
    }

    /// <summary>Where they are, and the sheet to open there.</summary>
    public string Place
    {
        get => _place;
        private set => Set(ref _place, value);
    }

    /// <param name="open">Why its line makes nothing just now: it is asked for already; "" when it is not.</param>
    public void Read(JsonElement set, string open)
    {
        _open = open;
        _line = set.Str("line");
        State = set.Str("state");
        Title = set.Str("name");
        Words = set.Str("words");
        var made = set.Long("made");
        Place = $"In {set.Str("folder")}" + (made <= 0 ? "" : string.Create(CultureInfo.InvariantCulture,
            $", made {DateTimeOffset.FromUnixTimeMilliseconds(made).ToLocalTime():yyyy-MM-dd HH:mm}: {ExportSheet.FileName} there says how to play them"));
        Actions.RefreshAll();
    }
}
