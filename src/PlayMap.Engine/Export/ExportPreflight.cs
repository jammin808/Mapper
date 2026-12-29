using PlayMap.Core.Bus;
using PlayMap.Core.Preflight;

namespace PlayMap.Engine.Export;

/// <summary>Preflight, section "export": an amber row for each export that failed and was not made since, its fix the line that asks for it
/// again; no row otherwise. Never red: a show opens without its files.</summary>
public sealed class ExportPreflight : IPreflightCheck
{
    public string Section => "export";

    public PreflightDepth MinDepth => PreflightDepth.Quick;

    public TimeSpan Budget => TimeSpan.FromSeconds(1);

    public Task<IReadOnlyList<PreflightRow>> RunAsync(PreflightContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        var node = context.Engine.Services.Settings.NodeId;
        return Task.FromResult<IReadOnlyList<PreflightRow>>([.. (context.Engine.Services.Export?.View.Failures ?? [])
            .Select(j => new PreflightRow("export.failed:" + j.Id, node, Section, j.Name, Light.Amber, "not exported", $"{j.Name}: {j.Words}", j.Line))]);
    }
}
