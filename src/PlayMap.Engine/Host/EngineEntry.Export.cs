using PlayMap.Engine.Export;

namespace PlayMap.Engine.Host;

public static partial class EngineEntry
{
    /// <summary>"export-worker": one export's own process (<see cref="ExportWorker"/>); it ends with its job.</summary>
    static partial void DispatchExport(string[] args, ref int? exit)
    {
        if (exit is null && args.Length > 0 && string.Equals(args[0], ExportJob.Word, StringComparison.OrdinalIgnoreCase))
            exit = ExportWorker.Run(args);
    }
}
