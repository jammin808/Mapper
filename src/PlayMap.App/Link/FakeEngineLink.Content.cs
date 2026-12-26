using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using PlayMap.Core.Content;
using PlayMap.Core.Control;
using PlayMap.Core.Model;
using PlayMap.Core.Modulation;
using PlayMap.Core.Wire;

namespace PlayMap.App.Link;

/// <summary>Effects, modulation and learn in the demo, with the engine's meaning and STATE shapes (fx.json, audio.json,
/// control.json): FX KINDS answers the built-in kinds, FX ADD puts a slot in STATE.fx.slots; MOD SOURCES answers the beat
/// clock and LFO names, MOD BIND/UNBIND/BYPASS keep STATE.modulation; BIND LEARN puts a learn in STATE.control.learning
/// for a target the node's own rule takes (<see cref="TargetLine"/>, refused with its words otherwise) and BIND
/// LEARN OFF ends it. A line that would change nothing is refused with the reason.</summary>
public sealed partial class FakeEngineLink
{
    /// <summary>The engine's built-in effect kinds (PlayMap.Render's FxCatalog), as FX KINDS names them.</summary>
    private static readonly (string Id, string Name, string Family)[] FxKinds =
    [
        ("fx.invert", "Invert", "colour"), ("fx.levels", "Levels", "colour"), ("fx.hsl", "Hue, saturation, lightness", "colour"),
        ("fx.threshold", "Threshold", "colour"), ("fx.blur", "Blur", "blur"), ("fx.vignette", "Vignette", "look"),
        ("fx.pixelate", "Pixelate", "look"), ("fx.mirror", "Mirror", "geometry"), ("fx.tile", "Tile", "geometry"),
        ("fx.feedback", "Feedback", "time"),
    ];

    private int _fxSlots;

    partial void TryContentVerbs(WireLine line, ref WireReply? reply)
    {
        var two = (line.Verb + " " + line.WordUpper(1)).Trim();
        reply = two switch
        {
            "FX KINDS" => Ok(JsonSerializer.Serialize(FxKinds.Select(k => new Dictionary<string, string> { ["id"] = k.Id, ["name"] = k.Name, ["family"] = k.Family }))),
            "FX ADD" => FxAdd(line),
            "MOD SOURCES" => Ok(ModSourcesJson()),
            "MOD BIND" => ModBind(line),
            "MOD UNBIND" => ModUnbind(line),
            "BIND LEARN" => BindLearn(line),
            _ => null,
        };
    }

    private WireReply FxAdd(WireLine line)
    {
        if (line.Count < 4)
            return Err("FX ADD <target> <kind> [AT <position>] [<name>]");
        var target = line.Word(2);
        var kind = line.Word(3);
        if (!_projectMirror.Json.Contains("\"" + target + "\"", StringComparison.Ordinal))
            return Err($"no target '{target}' — an output, surface, layer or canvas");
        if (FxKinds.FirstOrDefault(k => k.Id.Equals(kind, StringComparison.OrdinalIgnoreCase) || k.Id[3..].Equals(kind, StringComparison.OrdinalIgnoreCase)) is not { Id: not null } k)
            return Err($"no effect kind '{kind}' — FX KINDS lists them");
        var fx = Section("fx");
        if (fx["slots"] is not JsonArray slots)
        {
            slots = [];
            fx["slots"] = slots;
        }
        var id = "fx" + (++_fxSlots).ToString("x8", CultureInfo.InvariantCulture);
        slots.Add(new JsonObject { ["id"] = id, ["name"] = k.Name, ["kind"] = k.Id, ["target"] = target, ["state"] = "ok", ["words"] = "", ["mix"] = 1 });
        Moved();
        return Ok(id);
    }

    private static string ModSourcesJson()
    {
        string[] names = ["beat", "bar", "phrase", "beat:pulse", "bar:pulse", "bpm", "lfo:sine/4", "lfo:triangle/1b"];
        return JsonSerializer.Serialize(names.Select(n => new Dictionary<string, string> { ["source"] = n, ["determinism"] = "pure", ["words"] = "" }));
    }

    private WireReply ModBind(WireLine line)
    {
        if (line.Count < 5)
            return Err("MOD BIND <entity> <param> <source> [AMOUNT …]");
        var entity = line.Word(2);
        var param = line.Word(3);
        var project = (_lineStore ?? _store).Project;
        if (ModTargets.Find(project, entity) is not { Kind: ModEntityKind.Generator } generator)
            return Err($"no generator {entity}");
        if (!ModTargets.TryParam(project, generator, param, null, out _, out var name, out var why))
            return Err(why);
        if (!ModSource.TryParse(line.Word(4), out var source, out why))
            return Err(why);
        var binding = new ParamBinding(name, source.Canonical, 0.5, 0, BindingCurve.Linear, 0);
        var existing = generator.Bindings.FirstOrDefault(b => b.Param.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (existing == binding)
            return Err($"{generator.Name} {name} is already bound to {binding.Source} with these settings");
        return Bindings(generator, existing is null ? generator.Bindings.Add(binding) : generator.Bindings.Replace(existing, binding), "bound");
    }

    private WireReply ModUnbind(WireLine line)
    {
        if (line.Count < 4)
            return Err("MOD UNBIND <entity> <param>|ALL");
        var entity = line.Word(2);
        if (ModTargets.Find((_lineStore ?? _store).Project, entity) is not { Kind: ModEntityKind.Generator } generator)
            return Err($"no generator {entity}");
        if (generator.Bindings.IsEmpty)
            return Err($"{generator.Name} has no modulation");
        var all = line.WordUpper(3) == "ALL";
        var left = generator.Bindings.RemoveAll(b => all || b.Param.Equals(line.Word(3), StringComparison.OrdinalIgnoreCase));
        if (left.Length == generator.Bindings.Length)
            return Err($"{line.Word(3)} is not bound");
        return Bindings(generator, left, "unbound");
    }

    /// <summary>The generator's bindings are the project's, as on a node: the draft's for the blind draft's owner, else the show's, which
    /// STATE.modulation counts.</summary>
    private WireReply Bindings(ModEntity generator, ImmutableArray<ParamBinding> bindings, string done)
    {
        var reply = Edit("modulate " + generator.Name, p => ModTargets.WithBindings(p, generator, bindings), okText: done);
        Section("modulation")["bindings"] = _store.Project.Generators.Sum(g => g.Bindings.Length);
        Moved();
        return reply;
    }

    private WireReply BindLearn(WireLine line)
    {
        var control = Section("control");
        if (line.Count == 3 && line.WordUpper(2) == "OFF")
        {
            if (control["learning"] is not JsonObject)
                return Err("not learning — nothing to stop");
            control["learning"] = null;
            Moved();
            return Ok("learn stopped");
        }
        if (line.Count < 3)
            return Err("BIND LEARN [FROM <surface>] <target line> | BIND LEARN OFF");
        var target = line.RestAfter(2);
        if (TargetLine.Parse(target, out var why) is null)
            return Err(why);
        control["learning"] = new JsonObject { ["target"] = target, ["untilUnixMs"] = UnixMs + 30_000, ["words"] = "Move a control for " + target + " — Esc cancels" };
        Moved();
        return Ok("learning");
    }
}
