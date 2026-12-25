using System.Collections.Immutable;
using System.Text.Json;
using PlayMap.App.State;

namespace PlayMap.App.ViewModels.Map;

/// <summary>STATE <c>stage.unloaded</c> as the desk reads it: the meshes the node could not load, each with the node's words. A node that does
/// not publish it has none.</summary>
public sealed record UnloadedMeshes(ImmutableDictionary<string, string> Words)
{
    /// <summary>Why the mesh is not loaded, in the node's words; "" when it is, or the node has not said.</summary>
    public string Why(string meshId) => Words.GetValueOrDefault(meshId, "");

    public static UnloadedMeshes Of(StateSnapshot state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return state.Section("stage", Read);
    }

    private static UnloadedMeshes Read(JsonElement? stage) => new(stage is { ValueKind: JsonValueKind.Object } s
        ? s.Arr("unloaded").Where(m => m.Str("mesh").Length > 0).GroupBy(m => m.Str("mesh"), StringComparer.Ordinal)
            .ToImmutableDictionary(g => g.Key, g => g.First().Str("words", "it could not be loaded"), StringComparer.Ordinal)
        : ImmutableDictionary.Create<string, string>(StringComparer.Ordinal));
}
