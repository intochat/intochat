using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DigitalBrain.Invocation;

[UnconditionalSuppressMessage("Trimming", "IL2067", Justification = "Object types are rooted at compile time by AotPreservationGenerator.")]
[UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Object types are rooted at compile time by AotPreservationGenerator.")]
[UnconditionalSuppressMessage("Trimming", "IL2072", Justification = "Object types are rooted at compile time by AotPreservationGenerator.")]
[UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "Object types are rooted at compile time by AotPreservationGenerator.")]
[UnconditionalSuppressMessage("Trimming", "IL2077", Justification = "Object types are rooted at compile time by AotPreservationGenerator.")]
[UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Object types are rooted at compile time by AotPreservationGenerator.")]
internal sealed class RuntimeAotObjectConverter : IAotJsonConverter
{
    private readonly Type _type;
    private readonly ConstructorInfo? _ctor;
    private readonly ParameterInfo[] _ctorParams;
    private readonly PropertySlot[] _properties;
    private readonly string _discriminatorName;
    private readonly Dictionary<string, Type> _derivedByTag;
    private readonly Dictionary<Type, string> _tagByDerived;

    public RuntimeAotObjectConverter(Type type)
    {
        _type = type;
        _ctor = SelectConstructor(type);
        _ctorParams = _ctor?.GetParameters() ?? [];
        _properties = BuildProperties(type);
        var poly = type.GetCustomAttribute<JsonPolymorphicAttribute>();
        _discriminatorName = poly?.TypeDiscriminatorPropertyName ?? "$type";
        _derivedByTag = new(StringComparer.Ordinal);
        _tagByDerived = new();
        foreach (var attr in type.GetCustomAttributes<JsonDerivedTypeAttribute>(inherit: false))
        {
            var tag = attr.TypeDiscriminator?.ToString() ?? attr.DerivedType.Name;
            _derivedByTag[tag] = attr.DerivedType;
            _tagByDerived[attr.DerivedType] = tag;
        }
    }

    public object? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null) { return null; }
        using var doc = JsonDocument.ParseValue(ref reader);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException($"Expected JSON object for {type.Name}.");
        }
        if (_derivedByTag.Count > 0 && root.TryGetProperty(_discriminatorName, out var disc))
        {
            var tag = disc.ValueKind == JsonValueKind.String ? disc.GetString() : disc.GetRawText();
            if (tag is not null && _derivedByTag.TryGetValue(tag, out var derived) && derived != _type)
            {
                return RuntimeTypeInfoResolver.DeserializeAotElement(root, derived);
            }
        }
        return Materialize(root, options);
    }

    public void Write(Utf8JsonWriter writer, object value, JsonSerializerOptions options)
    {
        var actualType = value.GetType();
        if (_tagByDerived.TryGetValue(actualType, out var tag))
        {
            WritePolymorphic(writer, value, actualType, tag, options);
            return;
        }
        if (actualType != _type)
        {
            RuntimeAotConverters.Get(actualType).Write(writer, value, options);
            return;
        }
        writer.WriteStartObject();
        WriteProperties(writer, value, options);
        writer.WriteEndObject();
    }

    private void WritePolymorphic(Utf8JsonWriter writer, object value, Type actualType, string tag, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        writer.WriteString(_discriminatorName, tag);
        if (RuntimeAotConverters.Get(actualType) is RuntimeAotObjectConverter derivedConverter)
        {
            derivedConverter.WriteProperties(writer, value, options);
        }
        writer.WriteEndObject();
    }

    private void WriteProperties(Utf8JsonWriter writer, object value, JsonSerializerOptions options)
    {
        var ignoreNull = options.DefaultIgnoreCondition == JsonIgnoreCondition.WhenWritingNull;
        foreach (var slot in _properties)
        {
            if (!slot.CanRead) { continue; }
            var propVal = slot.Property.GetValue(value);
            if (propVal is null && ignoreNull) { continue; }
            writer.WritePropertyName(slot.GetJsonName(options));
            RuntimeTypeInfoResolver.WriteAotValue(writer, propVal, slot.Property.PropertyType, options);
        }
    }

    private object Materialize(JsonElement root, JsonSerializerOptions options)
    {
        var map = BuildElementMap(root);
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var instance = CreateInstance(map, used, options);
        foreach (var slot in _properties)
        {
            if (!slot.CanWrite) { continue; }
            var jsonName = slot.GetJsonName(options);
            if (used.Contains(jsonName) || used.Contains(slot.Property.Name)) { continue; }
            if (TryGetElement(map, jsonName, slot.Property.Name, out var elem))
            {
                var val = RuntimeTypeInfoResolver.DeserializeAotElement(elem, slot.Property.PropertyType);
                slot.Property.SetValue(instance, val);
            }
        }
        return instance;
    }

    private object CreateInstance(Dictionary<string, JsonElement> map, HashSet<string> used, JsonSerializerOptions options)
    {
        if (_ctor is null)
        {
            return Activator.CreateInstance(_type)!;
        }
        var args = new object?[_ctorParams.Length];
        for (var i = 0; i < _ctorParams.Length; i++)
        {
            var p = _ctorParams[i];
            var pName = p.Name ?? string.Empty;
            var jsonName = options.PropertyNamingPolicy?.ConvertName(pName) ?? pName;
            if (TryGetElement(map, jsonName, pName, out var elem))
            {
                args[i] = RuntimeTypeInfoResolver.DeserializeAotElement(elem, p.ParameterType);
                used.Add(jsonName);
                used.Add(pName);
            }
            else
            {
                args[i] = p.HasDefaultValue ? p.DefaultValue : GetDefault(p.ParameterType);
            }
        }
        return _ctor.Invoke(args);
    }

    private static Dictionary<string, JsonElement> BuildElementMap(JsonElement root)
    {
        var map = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        foreach (var prop in root.EnumerateObject())
        {
            map[prop.Name] = prop.Value;
        }
        return map;
    }

    private static bool TryGetElement(Dictionary<string, JsonElement> map, string jsonName, string clrName, out JsonElement element) =>
        map.TryGetValue(jsonName, out element) || map.TryGetValue(clrName, out element);

    private static object? GetDefault(Type type) =>
        type.IsValueType ? Activator.CreateInstance(type) : null;

    private static ConstructorInfo? SelectConstructor(Type type)
    {
        var ctors = type.GetConstructors(BindingFlags.Public | BindingFlags.Instance);
        if (ctors.Length == 0) { return null; }
        foreach (var c in ctors)
        {
            if (c.IsDefined(typeof(JsonConstructorAttribute), inherit: false)) { return c; }
        }
        ConstructorInfo? best = null;
        foreach (var c in ctors)
        {
            if (best is null || c.GetParameters().Length > best.GetParameters().Length) { best = c; }
        }
        return best;
    }

    private static PropertySlot[] BuildProperties(Type type)
    {
        var props = type.GetProperties(BindingFlags.Public | BindingFlags.Instance);
        var list = new List<PropertySlot>(props.Length);
        foreach (var prop in props)
        {
            if (prop.GetIndexParameters().Length > 0) { continue; }
            var ignore = prop.GetCustomAttribute<JsonIgnoreAttribute>();
            if (ignore is not null && ignore.Condition == JsonIgnoreCondition.Always) { continue; }
            var explicitName = prop.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name;
            list.Add(new PropertySlot(prop, explicitName));
        }
        return [.. list];
    }

    private readonly record struct PropertySlot(PropertyInfo Property, string? ExplicitName)
    {
        public bool CanRead => Property.CanRead && Property.GetMethod?.IsPublic == true;
        public bool CanWrite => Property.CanWrite && Property.SetMethod?.IsPublic == true;

        public string GetJsonName(JsonSerializerOptions options) =>
            ExplicitName ?? options.PropertyNamingPolicy?.ConvertName(Property.Name) ?? Property.Name;
    }
}

[UnconditionalSuppressMessage("Trimming", "IL2067", Justification = "Custom converters are preserved by AotPreservationGenerator.")]
[UnconditionalSuppressMessage("Trimming", "IL2072", Justification = "Custom converters are preserved by AotPreservationGenerator.")]
internal sealed class AotCustomConverterAdapter<T>(Type converterType) : IAotJsonConverter
{
    public object? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
        Resolve(type, options).Read(ref reader, type, options);

    public void Write(Utf8JsonWriter writer, object value, JsonSerializerOptions options) =>
        Resolve(value.GetType(), options).Write(writer, (T)value, options);

    [UnconditionalSuppressMessage("Trimming", "IL2077", Justification = "Custom JsonConverter types on contract DTOs are preserved at compile time.")]
    private JsonConverter<T> Resolve(Type type, JsonSerializerOptions options)
    {
        var instance = (JsonConverter)Activator.CreateInstance(converterType)!;
        return (JsonConverter<T>)(instance is JsonConverterFactory factory ? factory.CreateConverter(type, options)! : instance);
    }
}
