using Microsoft.Extensions.Logging;
using PlayMap.Engine.Export;

namespace PlayMap.Engine.Host;

/// <summary>The export part in the exe's composition: the queue, its worker this same exe in its "export-worker" role, and its preflight
/// check.</summary>
public sealed partial record EngineParts
{
    static partial void AddExportParts(List<EngineExtensionFactory> extensions) =>
        extensions.Add(setup => new ExportExtension(new ExportService(setup.Logs.CreateLogger("export"), home: setup.Home.Folder)));
}

/// <summary>The export part of a node: attached once the engine runs, its worker ended with the node.</summary>
public sealed class ExportExtension(ExportService service) : IEngineExtension
{
    public string Name => "export";

    public EngineServices Configure(EngineServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services with { Export = service, PreflightChecks = [.. services.PreflightChecks, new ExportPreflight()] };
    }

    public Task StartAsync(EngineCore engine, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(engine);
        service.Said += (words, ok) => engine.Journal.Add("export", words, ok: ok);
        service.Attach(engine);
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync() => service.DisposeAsync();
}
