using System.Globalization;
using System.Text.Json;
using PlayMap.App.Infrastructure;
using PlayMap.App.Link;
using PlayMap.App.State;
using PlayMap.App.ViewModels.Show;
using PlayMap.Core.Export;
using PlayMap.Core.Model;
using PlayMap.Engine.Export;

namespace PlayMap.App.ViewModels.Export;

/// <summary>One thing a list of a panel offers.</summary>
public sealed record ExportChoice(string Id, string Label)
{
    public override string ToString() => Label;
}

/// <summary>One line of what a file holds or does not: ✓ as the audience sees it, △ with a difference, ○ not in it.</summary>
public sealed record ExportLine(string Light, string Words);

/// <summary>A panel that says what files would be before they are made, in the words of the node's own EXPORT CHECK. It reads while it is shown, and
/// again as the show or the air moves; nothing is asked while the node would refuse the files, an armed show above all.</summary>
public abstract class ExportCheckPanel : ObservableObject
{
    /// <summary>The most seconds the node makes of what plays until told.</summary>
    protected const double MostSeconds = 86_400;

    private string _checked = "", _seconds = "", _why = "", _goes = "", _hint = "";
    private bool _isShown, _again, _asksSeconds;
    private IReadOnlyList<ExportLine> _holds = [], _leaves = [];
    private AirState _air = AirState.Normal;

    protected ExportCheckPanel(DeskSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        Session = session;
        Check = DeskAction.Run(session, "export.check", "Read again what will be in it", _ =>
        {
            Ask();
            return Reading;
        }, CheckLine, isEnabled: () => Refused is null).Look("fetch");
    }

    protected DeskSession Session { get; }

    /// <summary>The node's last answer to <see cref="CheckLine"/>; null while there is none.</summary>
    protected JsonElement? Answer { get; private set; }

    /// <summary>Why the node gave none; "" when it was not asked, or answered.</summary>
    protected string Failed { get; private set; } = "";

    public DeskAction Check { get; }

    /// <summary>The panel's right-click: its own buttons, and the rest of the export's lines.</summary>
    public abstract IReadOnlyList<DeskAction> Actions { get; }

    /// <summary>The read in flight (tests wait on it).</summary>
    public Task Reading { get; private set; } = Task.CompletedTask;

    public bool IsShown
    {
        get => _isShown;
        set
        {
            if (Set(ref _isShown, value) && value)
                Ask();
        }
    }

    /// <summary>The kinds of file there are; what the node cannot make of them it says once one is chosen.</summary>
    public IReadOnlyList<ExportChoice> Kinds { get; } = [.. ExportFormat.All.Select(f => new ExportChoice(f.Id, $"{f.Name} ({f.Ending})"))];

    /// <summary>Something chosen plays until a person's next GO, so how much of it goes in a file is asked.</summary>
    public bool AsksSeconds
    {
        get => _asksSeconds;
        protected set => Set(ref _asksSeconds, value);
    }

    /// <summary>The seconds the node gives when none are typed; "" when it gives none.</summary>
    public string SecondsHint
    {
        get => _hint;
        protected set => Set(ref _hint, value);
    }

    public string Seconds
    {
        get => _seconds;
        set
        {
            if (Set(ref _seconds, value ?? ""))
                Tell();
        }
    }

    /// <summary>The seconds typed; null when none are, or they are no number the node takes.</summary>
    protected double? Typed => double.TryParse(_seconds, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var s) && s is >= 0.001 and <= MostSeconds ? s : null;

    /// <summary>Why no file can be made of what is chosen, in plain words; "" when one can.</summary>
    public string Why
    {
        get => _why;
        protected set
        {
            if (Set(ref _why, value))
                Raise(nameof(HasWhy));
        }
    }

    public bool HasWhy => _why.Length > 0;

    public IReadOnlyList<ExportLine> Holds
    {
        get => _holds;
        protected set => SetList(ref _holds, value, nameof(Holds), nameof(HasReport));
    }

    public IReadOnlyList<ExportLine> Leaves
    {
        get => _leaves;
        protected set => SetList(ref _leaves, value, nameof(Leaves));
    }

    public bool HasReport => _holds.Count > 0;

    /// <summary>Where the files go and how large they can be.</summary>
    public string Goes
    {
        get => _goes;
        protected set => Set(ref _goes, value);
    }

    /// <summary>The node has the part that makes files: only then does its STATE have the block.</summary>
    public bool Makes { get; private set; }

    /// <summary>Why the node would refuse any file now: no line of the panel's own is sent while it would.</summary>
    protected string? Refused => !Session.IsLive ? "not connected to an engine" : !Makes ? "this node makes no files" : Session.GateWords(Line());

    /// <summary>Why the show as it is held has no file yet; what one would hold is said all the same.</summary>
    protected string? Held => Session.State is not { Root.ValueKind: JsonValueKind.Object } state ? null
        : state.Project.Path.Length == 0 ? ExportReport.NoPlace
        : BlindState.Read(state.Root.Obj("show")?.Obj("blind"))?.IsOf(Session) == true ? ExportReport.OfADraft
        : null;

    /// <summary>The line that makes what is chosen.</summary>
    protected abstract string Line();

    protected abstract string CheckLine();

    /// <summary>There is something to ask of.</summary>
    protected abstract bool HasChoice { get; }

    /// <summary>Puts the node's answer in words for what is chosen.</summary>
    protected abstract void Tell();

    protected abstract void ReadBlock(JsonElement? export);

    protected void SetList<T>(ref IReadOnlyList<T> list, IReadOnlyList<T> value, params ReadOnlySpan<string> names)
    {
        if (list.SequenceEqual(value))
            return;
        list = value;
        Raise(names);
    }

    public void OnState(StateSnapshot state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var export = state.Root.ValueKind == JsonValueKind.Object ? state.Root.Obj("export") : null;
        Makes = export is not null;
        // Another node, or something else on the air: what was read is read again.
        if (Epoch != Session.LinkEpoch)
            (Answer, Failed) = (null, "");
        if (_air != state.Air)
        {
            _air = state.Air;
            Ask();
        }
        ReadBlock(export);
        Epoch = Session.LinkEpoch;
    }

    /// <summary>The link the last STATE came over.</summary>
    protected long Epoch { get; private set; } = -1;

    public virtual void RefreshActions()
    {
        if (!_isShown)
            return;
        // A door that opened again: the panel reads what it could not ask.
        if (Answer is null && Failed.Length == 0 && Reading.IsCompleted && Refused is null)
            Ask();
        else
            Tell();
    }

    /// <summary>Reads what the chosen files would be, the latest choice's answer alone.</summary>
    protected void Ask()
    {
        _again = true;
        if (Reading.IsCompleted)
            Reading = ReadAsync();
    }

    private async Task ReadAsync()
    {
        while (_again)
        {
            _again = false;
            var line = CheckLine();
            if (_checked != line)
                Answer = null;
            Failed = "";
            Tell();
            if (!_isShown || !HasChoice || Refused is not null)
            {
                Answer = null;
                Tell();
                return;
            }
            var reply = await Session.SendQuietAsync(line);
            if (_again)
                continue;
            _checked = line;
            (Answer, Failed) = reply.Ok ? Parse(reply.Text) : (null, DeskSession.Plain(reply.Text));
            Tell();
        }
    }

    protected static (JsonElement?, string) Parse(string text)
    {
        try
        {
            using var doc = JsonDocument.Parse(text);
            return (doc.RootElement.Clone(), "");
        }
        catch (JsonException)
        {
            return (null, "the node's answer could not be read");
        }
    }

    /// <summary>Where the files land, seen from this desk.</summary>
    protected string Beside => $"{ExportService.FolderName} beside the show{(Session.Transport == "desk" ? "" : ", on " + Session.State.Name)}";

    /// <summary>What a picture is of a HAP Q file at most: a byte a pixel, in blocks of 4 × 4, before its last packing.</summary>
    protected static double HapBytes(Output o) => (double)((o.Width + 3) / 4 * 4) * ((o.Height + 3) / 4 * 4);

    /// <summary>What a flat picture's last packing leaves of it.</summary>
    protected const double HapLeast = 1 / 20.0;

    /// <summary>What AV1 was measured to take at most of the same picture, pure noise; its least has no floor worth a word.</summary>
    protected const double Av1Most = 0.75;

    /// <summary>AV1's sound beside the other's.</summary>
    protected const double Av1Sound = 1 / 9.0;

    /// <summary>"15 s", "12 min 30 s", "1 h 5 min".</summary>
    internal static string Length(double seconds)
    {
        var whole = (long)Math.Round(seconds);
        return seconds < 60 ? seconds.ToString("0.#", CultureInfo.InvariantCulture) + " s"
            : whole < 3600 ? string.Create(CultureInfo.InvariantCulture, $"{whole / 60} min") + (whole % 60 > 0 ? string.Create(CultureInfo.InvariantCulture, $" {whole % 60} s") : "")
            : string.Create(CultureInfo.InvariantCulture, $"{whole / 3600} h {whole % 3600 / 60} min");
    }

    protected static string Bytes(double bytes) => bytes >= 1e9 ? (bytes / 1e9).ToString("0.#", CultureInfo.InvariantCulture) + " GB"
        : Math.Max(1, bytes / 1e6).ToString("0", CultureInfo.InvariantCulture) + " MB";
}
