using PlayMap.Core.Bus;
using PlayMap.Core.Preflight;

namespace PlayMap.Engine.Export;

/// <summary>Preflight, section "export": an amber row for each export that failed and was not made since, its fix the line that asks for it
/// again, and a row for each playlist whose backup files were made: green while they are there whole and made of the show as it is, amber with
/// what is not so otherwise. Never red: a show opens without its files.
///
/// <para>Quick looks at names, sizes and times, and says of a file written since anybody read it that it is not known; Full has it read, off
/// every lane, and waits a while for that.</para></summary>
public sealed class ExportPreflight : IPreflightCheck
{
    private const string OnThisMachine = "A copy on another machine or a stick is not seen from here";

    /// <summary>What a green rests on: a file is read once, and again when either of the two is another.</summary>
    private const string GoesBy = "Its files are known by their sizes and times: one whose bytes changed under both is not seen. ";

    public string Section => "export";

    public PreflightDepth MinDepth => PreflightDepth.Quick;

    public TimeSpan Budget => TimeSpan.FromSeconds(10);

    /// <summary>How long a look is waited for, and in a full run the reading of every file.</summary>
    internal TimeSpan QuickWait { get; init; } = TimeSpan.FromSeconds(1);

    internal TimeSpan FullWait { get; init; } = TimeSpan.FromSeconds(8);

    public async Task<IReadOnlyList<PreflightRow>> RunAsync(PreflightContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Engine.Services.Export is not { } service)
            return [];
        var node = context.Engine.Services.Settings.NodeId;
        var whole = context.Depth == PreflightDepth.Full && !context.Armed;
        var read = true;
        try
        {
            await service.LookAsync(whole, ct).WaitAsync(whole ? FullWait : QuickWait, ct);
        }
        catch (TimeoutException)
        {
            read = !whole;
        }
        var view = service.View;
        return
        [
            .. view.Failures.Select(j => new PreflightRow("export.failed:" + j.Id, node, Section, j.Name, Light.Amber, "not exported", $"{j.Name}: {j.Words}", j.Line)),
            .. view.Sets.Select(s => new PreflightRow("export.set:" + s.Folder, node, Section, s.Name, s.Light, s.State,
                $"backup files of {s.Name}: {s.Words}. {(read || s.State != "unknown" ? "" : "They are still being read: run it again in a while. ")}{(s.Light == Light.Green ? GoesBy : "")}{OnThisMachine}", s.Light == Light.Green ? "" : s.Line)),
        ];
    }
}
