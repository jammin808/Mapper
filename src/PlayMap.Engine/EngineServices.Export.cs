namespace PlayMap.Engine;

public sealed partial record EngineServices
{
    /// <summary>The show's outputs as files (EXPORT OUTPUT, STATE.export). Null on a bare core: its verbs refuse with the words why.</summary>
    public Export.ExportService? Export { get; init; }
}
