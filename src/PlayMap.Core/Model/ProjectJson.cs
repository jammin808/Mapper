using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Text.RegularExpressions;

namespace PlayMap.Core.Model;

/// <summary>A project file as <see cref="ProjectJson.Read"/> read it: the project, the outputs whose blend γ it read as the measured one,
/// and its load note naming them ("" when it moved nothing).</summary>
public sealed record ProjectRead(Project Project, ImmutableArray<string> MovedOutputs, string Note);

/// <summary>The project's file and wire form: camel-case JSON, enums as words, every list written (empty as
/// []), read leniently — an older or hand-written file with a list missing reads as empty, never as a
/// broken model. The same options serialise one entity for GET and read one back for SET, so the field
/// paths an AI sees are the ones it writes.</summary>
public static partial class ProjectJson
{
    /// <summary>The model as it is, an output's blend γ included: what <see cref="OutputJson"/> writes from and reads into.</summary>
    private static readonly JsonSerializerOptions Inner = Create(indented: false, outputs: false);

    public static readonly JsonSerializerOptions Options = Create(indented: true);

    public static readonly JsonSerializerOptions Compact = Create(indented: false);

    /// <summary>The file's key beside an output's blend.gamma for <see cref="BlendSettings.Gamma"/>.</summary>
    public const string GammaOverrideKey = "gammaOverride";

    private static JsonSerializerOptions Create(bool indented, bool outputs = true)
    {
        var o = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DictionaryKeyPolicy = null,
            WriteIndented = indented,
            NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
            PropertyNameCaseInsensitive = true,
            TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { StoredOnly } },
        };
        o.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
        if (outputs)
            o.Converters.Add(new OutputJson());
        o.MakeReadOnly();
        return o;
    }

    /// <summary>An output in the file and on the wire: as the model holds it, but for its blend's γ, written twice. <c>gamma</c> is the
    /// γ the fades are drawn through (<see cref="Output.DrawnBlendGamma"/>), what every earlier build reads, so a backup, a desk or a
    /// build that predates the override draws the same fades; <c>gammaOverride</c> beside it is <see cref="BlendSettings.Gamma"/>
    /// (above 0 the γ drawn through, 0 the measured γ, else 2.2). A blend that names an override is read by it; one that names none, or
    /// a null one (an earlier build's file, a line that sets the whole blend) reads its gamma as the override.</summary>
    private sealed class OutputJson : JsonConverter<Output>
    {
        public override Output? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var node = JsonNode.Parse(ref reader, NodeOptions);
            if (node is JsonObject output && Child(output, "blend") is JsonObject blend
                && blend.FirstOrDefault(kv => kv.Key.Equals(GammaOverrideKey, StringComparison.OrdinalIgnoreCase)) is { Key: { } key } given)
            {
                blend.Remove(key);
                if (given.Value is not null)
                    blend[blend.Select(kv => kv.Key).FirstOrDefault(k => k.Equals("gamma", StringComparison.OrdinalIgnoreCase)) ?? "gamma"] =
                        given.Value.DeepClone();
            }
            return node.Deserialize<Output>(Inner);
        }

        public override void Write(Utf8JsonWriter writer, Output value, JsonSerializerOptions options)
        {
            var node = JsonSerializer.SerializeToNode(value, Inner)!.AsObject();
            if (node["blend"] is JsonObject blend && blend.IndexOf("gamma") is >= 0 and var at)
            {
                blend["gamma"] = value.DrawnBlendGamma();
                blend.Insert(at + 1, GammaOverrideKey, value.Blend.Gamma);
            }
            node.WriteTo(writer, options);
        }
    }

    /// <summary>Only what a value is made from is written: a property with no setter and no constructor
    /// parameter of its name is derived (a vector's length, a rectangle's right edge, a lens's throw ratio)
    /// and is left out of files and SET lines.</summary>
    private static void StoredOnly(JsonTypeInfo info)
    {
        if (info.Kind != JsonTypeInfoKind.Object)
            return;
        var made = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in info.Type.GetConstructors())
            foreach (var p in c.GetParameters())
                if (p.Name is not null)
                    made.Add(p.Name);
        for (var i = info.Properties.Count - 1; i >= 0; i--)
        {
            var p = info.Properties[i];
            var name = (p.AttributeProvider as MemberInfo)?.Name ?? p.Name;
            if (p.Set is null && !made.Contains(name))
                info.Properties.RemoveAt(i);
        }
    }

    public static string Serialize(Project project) => JsonSerializer.Serialize(project, Options);

    /// <summary>The model a text holds, as it holds it: no reading rule of an older schema applied (the node's own project, a test's).
    /// A file being opened into a store is read by <see cref="Read"/>.</summary>
    public static Project Deserialize(string json) =>
        Sanitize(Read<Project>(ParseTree(json, ofShow: true), refuseNulls: false) ?? throw new JsonException("The file holds no project."));

    /// <summary>A project file read as this build reads it: the model the text holds and, for a file of a schema before
    /// <see cref="Project.CurrentSchema"/>, that schema's reading rules applied (<see cref="ReadGammaAsTheHands"/>) and the schema
    /// raised, so the project means what the file meant and saves as this build writes. The note names every output the rules moved
    /// ("" when none did).</summary>
    public static ProjectRead Read(string json)
    {
        var project = Deserialize(json);
        if (project.Schema >= Project.CurrentSchema)
            return new ProjectRead(project, [], "");
        var (read, moved) = ReadGammaAsTheHands(project);
        return new ProjectRead(read with { Schema = Project.CurrentSchema }, moved, GammaNote(read, moved));
    }

    /// <summary>Schema 1's blend γ as schema 2 reads it. Schema 1 stored a γ in every output, 2.2 unless a person typed another or an
    /// accept wrote the measured one; schema 2's 0 means the measured γ (else 2.2). A stored γ of 2.2, or one a result wrote (it is
    /// not the output's <see cref="Output.HandGamma"/>), reads as 0 wherever 0 draws that same γ, so no pixel moves; every other γ is
    /// a person's and stays. Answers the project and the ids of the outputs it moved, in project order.</summary>
    public static (Project Project, ImmutableArray<string> Moved) ReadGammaAsTheHands(Project project)
    {
        ArgumentNullException.ThrowIfNull(project);
        var moved = ImmutableArray.CreateBuilder<string>();
        var outputs = project.Outputs;
        for (var i = 0; i < outputs.Length; i++)
        {
            var o = outputs[i];
            var stored = o.Blend.Gamma;
            if (stored <= 0)
                continue;
            var asZero = o.Blend with { Gamma = 0 };
            if (!(Same(stored, BlendSettings.AssumedGamma) || o.HandGamma(project) == 0) || !Same(asZero.DrawnGamma(o.Measured), stored))
                continue;
            outputs = outputs.SetItem(i, o with { Blend = asZero });
            moved.Add(o.Id);
        }
        return moved.Count == 0 ? (project, []) : (project with { Outputs = outputs }, moved.ToImmutable());
    }

    private static bool Same(double a, double b) => Math.Abs(a - b) < 1e-9;

    private static string GammaNote(Project project, ImmutableArray<string> moved)
    {
        if (moved.IsEmpty)
            return "";
        var names = string.Join(", ", moved.Select(id => $"{project.FindOutput(id)?.Name} ({id})"));
        return $"{names}: the blend γ the file stored reads as 0, the measured γ (else 2.2), which draws the same γ";
    }

    public static string SerializeEntity<T>(T entity, bool indented = false) =>
        JsonSerializer.Serialize(entity, indented ? Options : Compact);

    public static T DeserializeEntity<T>(string json) =>
        Sanitize(Read<T>(ParseTree(json), refuseNulls: false) ?? throw new JsonException("No value."));

    private static readonly JsonNodeOptions NodeOptions = new() { PropertyNameCaseInsensitive = true };

    private static readonly JsonDocumentOptions DocumentOptions = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    /// <summary>A JSON text as a tree, read as the model reader reads text: comments and trailing commas are allowed, keys match
    /// in any case, and a key given twice keeps its last value. A malformed text throws <see cref="JsonException"/>, and one that holds half
    /// of a UTF-16 pair, written out or escaped, is malformed.</summary>
    public static JsonNode? ParseTree(string json) => ParseTree(json, ofShow: false);

    /// <param name="ofShow">The text is a whole project's: a drawing's record in it that holds half of a pair is none.</param>
    private static JsonNode? ParseTree(string json, bool ofShow)
    {
        ArgumentNullException.ThrowIfNull(json);
        for (var i = json.AsSpan().IndexOfAnyInRange('\ud800', '\udfff'); i >= 0 && i < json.Length; i++)
        {
            if (!char.IsSurrogate(json[i]))
                continue;
            if (!char.IsSurrogatePair(json, i))
                throw new HalfPairException(string.Create(CultureInfo.InvariantCulture, $"on line {json.AsSpan(0, i).Count('\n') + 1}"));
            i++;
        }
        // A text that escapes no part of a pair holds no half of one, so its places need not be told.
        return Copy(JsonElement.Parse(json, DocumentOptions), EscapedSurrogate.IsMatch(json) ? "" : null, ofShow);
    }

    /// <summary>Half of a UTF-16 pair, which is no character, in a text: said with where it stands.</summary>
    private sealed class HalfPairException(string where) : JsonException("the text is malformed: half of a UTF-16 pair, which is no character, stands " + where);

    [GeneratedRegex(@"\\u[dD][89a-fA-F]", RegexOptions.CultureInvariant)]
    private static partial Regex EscapedSurrogate { get; }

    /// <summary>The places of what a show remembers of a drawing (<see cref="Surface.Drawing"/>, <see cref="Stage.Drawings"/>), which never
    /// keeps it from opening.</summary>
    [GeneratedRegex("^stage/(surfaces/[0-9]+/drawing|drawings/[0-9]+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DrawingRecord { get; }

    /// <param name="at">The value's place, its keys and numbers from the root; null where the text can hold no half of a pair.</param>
    private static JsonNode? Copy(JsonElement element, string? at, bool ofShow)
    {
        if (ofShow && at is not null && DrawingRecord.IsMatch(at))
        {
            try
            {
                return Copy(element, at, ofShow: false);
            }
            catch (HalfPairException)
            {
                return null;
            }
        }
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                var obj = new JsonObject(NodeOptions);
                foreach (var prop in element.EnumerateObject())
                {
                    string name;
                    try
                    {
                        name = prop.Name;
                    }
                    catch (InvalidOperationException)
                    {
                        throw new HalfPairException("in a key" + (string.IsNullOrEmpty(at) ? "" : " at " + at));
                    }
                    obj.Remove(name);
                    obj[name] = Copy(prop.Value, at is null ? null : Within(at, name), ofShow);
                }
                return obj;
            case JsonValueKind.Array:
                var list = new JsonArray(NodeOptions);
                foreach (var item in element.EnumerateArray())
                    list.Add(Copy(item, at is null ? null : Within(at, list.Count.ToString(CultureInfo.InvariantCulture)), ofShow));
                return list;
            case JsonValueKind.Null:
            case JsonValueKind.Undefined:
                return null;
            case JsonValueKind.String when at is not null:
                try
                {
                    // The tree keeps the element, whose text is only read, and only then refused, by whoever asks for it.
                    _ = element.GetString();
                }
                catch (InvalidOperationException)
                {
                    throw new HalfPairException(at.Length == 0 ? "in it" : "at " + at);
                }
                return JsonValue.Create(element, NodeOptions);
            default:
                return JsonValue.Create(element, NodeOptions);
        }
    }

    private static string Within(string at, string part) => at.Length == 0 ? part : at + "/" + part;

    /// <summary>The model read from a JSON tree, after <see cref="DropNullScalars"/>.</summary>
    private static T? Read<T>(JsonNode? node, bool refuseNulls)
    {
        if (node is null)
            return default;
        DropNullScalars(node, Inner.GetTypeInfo(typeof(T)), refuseNulls);
        return node.Deserialize<T>(Options);
    }

    /// <summary>A null for a property set after construction whose type cannot hold one (a number, a flag, an enum, a
    /// non-nullable string) is dropped from the tree, so the property keeps its declared default — or, for an edit
    /// (<paramref name="refuseNulls"/>), refused with the field's name; a null for a constructor parameter is left for the
    /// reader to refuse.</summary>
    private static void DropNullScalars(JsonNode node, JsonTypeInfo info, bool refuseNulls)
    {
        switch (info.Kind)
        {
            case JsonTypeInfoKind.Object when node is JsonObject obj:
                foreach (var prop in info.Properties)
                {
                    if (!obj.TryGetPropertyValue(prop.Name, out var value))
                        continue;
                    if (value is not null)
                        DropNullScalars(value, Inner.GetTypeInfo(prop.PropertyType), refuseNulls);
                    else if (prop.AssociatedParameter is null && CannotHoldNull(prop))
                    {
                        if (refuseNulls)
                            throw new EditRefusedException($"'{prop.Name}' does not take null");
                        obj.Remove(prop.Name);
                    }
                }
                break;
            case JsonTypeInfoKind.Enumerable when node is JsonArray list && info.ElementType is { } elementType:
                var element = Inner.GetTypeInfo(elementType);
                foreach (var item in list)
                    if (item is not null)
                        DropNullScalars(item, element, refuseNulls);
                break;
            case JsonTypeInfoKind.Dictionary when node is JsonObject map && info.ElementType is { } valueType:
                var entry = Inner.GetTypeInfo(valueType);
                foreach (var (_, item) in map)
                    if (item is not null)
                        DropNullScalars(item, entry, refuseNulls);
                break;
        }
    }

    private static bool CannotHoldNull(JsonPropertyInfo p) =>
        p.PropertyType.IsValueType ? Nullable.GetUnderlyingType(p.PropertyType) is null : p.PropertyType == typeof(string) && !p.IsSetNullable;

    /// <summary>Applies one field edit to an entity: serialise, set the dotted camel-case path to the JSON
    /// value, read back (the model's types validate the shape). "content.source" on a surface,
    /// "warp.pin.topLeft" on an output, "items.2.label" for a list element.</summary>
    public static T SetPath<T>(T entity, string path, string jsonValue)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        // An output's blend.gamma is the γ drawn, which follows from the override: a line that sets it sets the override.
        var overrides = typeof(T) == typeof(Output) && (path.Equals("blend.gamma", StringComparison.OrdinalIgnoreCase)
            || path.Equals("blend." + GammaOverrideKey, StringComparison.OrdinalIgnoreCase));
        if (overrides)
            path = "blend." + GammaOverrideKey;
        var root = JsonSerializer.SerializeToNode(entity, Compact) ?? throw new EditRefusedException("Nothing to edit.");
        JsonNode? value;
        try
        {
            value = ParseTree(jsonValue);
        }
        catch (HalfPairException ex)
        {
            throw new EditRefusedException($"'{path}' does not take that value ({ex.Message})");
        }
        catch (JsonException)
        {
            // A bare word reads as a string, so SET sf1 name Lobby works without quotes.
            value = JsonValue.Create(jsonValue);
        }
        if (overrides && value is null)
            throw new EditRefusedException($"'{path}' does not take null");
        var parts = path.Split('.', StringSplitOptions.RemoveEmptyEntries);
        JsonNode node = root;
        for (var i = 0; i < parts.Length - 1; i++)
            node = Child(node, parts[i]) ?? throw new EditRefusedException($"no field '{string.Join('.', parts[..(i + 1)])}'");
        var last = parts[^1];
        switch (node)
        {
            case JsonObject obj:
                var key = obj.Select(kv => kv.Key).FirstOrDefault(k => k.Equals(last, StringComparison.OrdinalIgnoreCase))
                    ?? throw new EditRefusedException($"no field '{path}'");
                obj[key] = value;
                break;
            case JsonArray arr when int.TryParse(last, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var idx) && idx >= 0 && idx < arr.Count:
                arr[idx] = value;
                break;
            default:
                throw new EditRefusedException($"no field '{path}'");
        }
        try
        {
            return Sanitize(Read<T>(root, refuseNulls: true) ?? throw new EditRefusedException("The value made nothing."));
        }
        catch (JsonException ex)
        {
            throw new EditRefusedException($"'{path}' does not take that value ({ex.Message.Split('.')[0]})");
        }
    }

    private static JsonNode? Child(JsonNode node, string part) => node switch
    {
        JsonObject o => o.FirstOrDefault(kv => kv.Key.Equals(part, StringComparison.OrdinalIgnoreCase)).Value,
        JsonArray a when int.TryParse(part, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var i) && i >= 0 && i < a.Count => a[i],
        _ => null,
    };

    /// <summary>Replaces every default (uninitialised) immutable array in a model graph with an empty one, every
    /// null sorted dictionary with an empty one, and every null non-nullable nested record with its type's
    /// <c>Default</c>, <c>Empty</c>, <c>None</c> or <c>Auto</c> — on clones; the object handed in is never written. A
    /// property declared nullable (<c>T?</c>) keeps its null.</summary>
    public static T Sanitize<T>(T value) => (T)SanitizeObject(value!)!;

    /// <summary>The names of the static instances a model type offers as "nothing set".</summary>
    private static readonly string[] RestNames = ["Default", "Empty", "None", "Auto"];

    /// <summary>Per property: what a null reads as (<see cref="NoRest"/> when the null stays).</summary>
    private static readonly ConcurrentDictionary<PropertyInfo, object> RestOf = new();

    private static readonly object NoRest = new();

    private static object? RestFor(PropertyInfo prop)
    {
        var rest = RestOf.GetOrAdd(prop, static p =>
        {
            var t = p.PropertyType;
            if (!t.IsClass || new NullabilityInfoContext().Create(p).WriteState != NullabilityState.NotNull)
                return NoRest;
            var isSortedDictionary = t.IsGenericType && t.GetGenericTypeDefinition() == typeof(ImmutableSortedDictionary<,>);
            if (t.Namespace?.StartsWith("System", StringComparison.Ordinal) == true && !isSortedDictionary)
                return NoRest;
            if (isSortedDictionary)
            {
                var empty = t.GetField(nameof(ImmutableSortedDictionary<int, int>.Empty), BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
                return t.GetGenericArguments()[0] == typeof(string)
                    ? t.GetMethod(nameof(ImmutableSortedDictionary<int, int>.WithComparers), [typeof(IComparer<string>)])!.Invoke(empty, [StringComparer.Ordinal])!
                    : empty;
            }
            foreach (var name in RestNames)
                if (t.GetField(name, BindingFlags.Public | BindingFlags.Static) is { IsInitOnly: true } f && f.FieldType == t && f.GetValue(null) is { } v)
                    return v;
            return NoRest;
        });
        return ReferenceEquals(rest, NoRest) ? null : rest;
    }

    private static object? SanitizeObject(object? value)
    {
        if (value is null)
            return null;
        var type = value.GetType();
        if (type.IsPrimitive || value is string || type.IsEnum || type.Namespace?.StartsWith("System", StringComparison.Ordinal) == true && !IsImmutableArray(type))
            return value;
        if (IsImmutableArray(type))
            return SanitizeArray(value, type);
        if (!type.IsClass || type.GetMethod("<Clone>$") is not { } clone)
            return value;
        object? copy = null;
        foreach (var prop in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!prop.CanRead || !prop.CanWrite || prop.GetIndexParameters().Length > 0)
                continue;
            var old = prop.GetValue(value);
            var fixedValue = old is null ? RestFor(prop) : SanitizeObject(old);
            if (!ReferenceEquals(old, fixedValue) && !Equals(old, fixedValue))
            {
                copy ??= clone.Invoke(value, null);
                prop.SetValue(copy, fixedValue);
            }
        }
        return copy ?? value;
    }

    private static bool IsImmutableArray(Type t) => t.IsGenericType && t.GetGenericTypeDefinition() == typeof(ImmutableArray<>);

    private static object SanitizeArray(object value, Type type)
    {
        var isDefault = (bool)type.GetProperty(nameof(ImmutableArray<int>.IsDefault))!.GetValue(value)!;
        var elementType = type.GetGenericArguments()[0];
        if (isDefault)
            return type.GetField(nameof(ImmutableArray<int>.Empty), BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
        if (elementType.IsPrimitive || elementType == typeof(string) || elementType.IsValueType)
            return value;
        var items = ((IEnumerable)value).Cast<object?>().ToList();
        var changed = false;
        for (var i = 0; i < items.Count; i++)
        {
            var f = SanitizeObject(items[i]);
            if (!ReferenceEquals(f, items[i]))
            {
                items[i] = f;
                changed = true;
            }
        }
        if (!changed)
            return value;
        var builder = typeof(ImmutableArray).GetMethods()
            .First(m => m.Name == nameof(ImmutableArray.CreateRange) && m.GetParameters().Length == 1)
            .MakeGenericMethod(elementType);
        var typed = typeof(Enumerable).GetMethod(nameof(Enumerable.Cast))!.MakeGenericMethod(elementType).Invoke(null, [items])!;
        return builder.Invoke(null, [typed])!;
    }
}
