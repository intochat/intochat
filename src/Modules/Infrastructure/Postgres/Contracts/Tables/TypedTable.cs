using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace IntoChat.OS.Modules.Postgres.Tables;

/// <summary>Marks the primary-key property of a row type used with <see cref="TypedTable{TRow}"/>.</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class TableKeyAttribute : Attribute;

/// <summary>Typed wrapper over <see cref="ITable"/> mapping a record or class to table columns via JSON.</summary>
public interface ITable<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicProperties)] TRow> where TRow : class
{
    TableDefinition Definition { get; }
    Task<AcceptedTable> Define();
    Task<bool> Upsert(TRow row);
    Task<TRow?> Read(string key);
    Task<bool> Delete(string key);
    Task<IReadOnlyList<TRow>> Page(int skip = 0, int take = 50);
}

/// <summary>Extension helpers for wrapping an <see cref="ITable"/> as <see cref="ITable{TRow}"/>.</summary>
public static class TypedTableExtensions
{
    public static ITable<TRow> Typed<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicProperties)] TRow>(
        this ITable table,
        JsonSerializerOptions? jsonOptions = null)
        where TRow : class
        => new TypedTable<TRow>(table, jsonOptions);
}

/// <summary>Typed wrapper over <see cref="ITable"/> backed by <see cref="System.Text.Json"/>.</summary>
public sealed class TypedTable<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicProperties)] TRow> : ITable<TRow> where TRow : class
{
    private static readonly ConcurrentDictionary<Type, RowSchema> Schemas = new();

    private readonly ITable _table;
    private readonly JsonSerializerOptions? _jsonOptions;
    private readonly RowSchema _schema;

    public TypedTable(ITable table, JsonSerializerOptions? jsonOptions = null)
    {
        ArgumentNullException.ThrowIfNull(table);
        _table = table;
        _jsonOptions = jsonOptions;
        _schema = Schemas.GetOrAdd(typeof(TRow), static _ => RowSchema.Build(typeof(TRow)));
    }

    public TableDefinition Definition => _schema.Definition;

    public Task<AcceptedTable> Define() => _table.Define(_schema.Definition);

    public Task<bool> Upsert(TRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        var keyValue = SerializeProperty(_schema.KeyProperty, row);
        var values = new TableValue[_schema.ValueProperties.Length];
        for (var i = 0; i < _schema.ValueProperties.Length; i++)
        {
            values[i] = SerializeProperty(_schema.ValueProperties[i], row);
        }
        return _table.Upsert([keyValue], values);
    }

    public async Task<TRow?> Read(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        var row = await _table.Read([EncodeKey(key)]).ConfigureAwait(false);
        return row is null ? null : Deserialize(row);
    }

    public Task<bool> Delete(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return _table.Delete([EncodeKey(key)]);
    }

    public async Task<IReadOnlyList<TRow>> Page(int skip = 0, int take = 50)
    {
        var rows = await _table.Page(skip, take).ConfigureAwait(false);
        var result = new TRow[rows.Length];
        for (var i = 0; i < rows.Length; i++)
        {
            result[i] = Deserialize(rows[i]);
        }
        return result;
    }

    private TableValue EncodeKey(string key)
    {
        var json = _schema.KeyProperty.ColumnType == "number"
            ? key
            : JsonSerializer.Serialize(key, InfrastructureJsonContext.Default.String);
        return new TableValue(_schema.KeyProperty.ColumnName, json);
    }

    private TableValue SerializeProperty(ColumnBinding binding, TRow row)
    {
        var raw = binding.Property.GetValue(row);
        if (raw is null)
        {
            return new TableValue(binding.ColumnName, "null");
        }
        if (raw is DateTime dt)
        {
            var utc = dt.Kind == DateTimeKind.Unspecified
                ? DateTime.SpecifyKind(dt, DateTimeKind.Utc)
                : dt.ToUniversalTime();
            return new TableValue(binding.ColumnName, JsonSerializer.Serialize(new DateTimeOffset(utc), InfrastructureJsonContext.Default.DateTimeOffset));
        }
        if (_jsonOptions?.TypeInfoResolver is not null && _jsonOptions.TryGetTypeInfo(binding.Property.PropertyType, out var typeInfo))
        {
            return new TableValue(binding.ColumnName, JsonSerializer.Serialize(raw, typeInfo));
        }
        return new TableValue(binding.ColumnName, SerializeValueToJson(raw));
    }

    private TRow Deserialize(TableValue[] row)
    {
        if (_jsonOptions?.TypeInfoResolver is not null && _jsonOptions.TryGetTypeInfo(typeof(TRow), out var rawInfo) && rawInfo is JsonTypeInfo<TRow> typedInfo)
        {
            var obj = new JsonObject();
            foreach (var cell in row)
            {
                if (_schema.ByColumnName.TryGetValue(cell.Column, out var binding))
                {
                    obj[binding.Property.Name] = JsonNode.Parse(cell.Json);
                }
            }
            return obj.Deserialize(typedInfo)
                ?? throw new InvalidOperationException($"Failed to deserialize row of type {typeof(TRow).Name}.");
        }

        var cellsByProperty = new Dictionary<string, string>(row.Length, StringComparer.OrdinalIgnoreCase);
        foreach (var cell in row)
        {
            if (_schema.ByColumnName.TryGetValue(cell.Column, out var binding))
            {
                cellsByProperty[binding.Property.Name] = cell.Json;
            }
        }

        return BindRow(cellsByProperty);
    }

    private TRow BindRow(Dictionary<string, string> cellsByProperty)
    {
        var ctors = typeof(TRow).GetConstructors(BindingFlags.Public | BindingFlags.Instance);
        var primary = ctors
            .OrderByDescending(static c => c.GetParameters().Length)
            .FirstOrDefault()
            ?? throw new InvalidOperationException($"Row type {typeof(TRow).Name} has no public constructor.");

        var parameters = primary.GetParameters();
        if (parameters.Length > 0)
        {
            var args = new object?[parameters.Length];
            var matched = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < parameters.Length; i++)
            {
                var p = parameters[i];
                var name = p.Name ?? string.Empty;
                if (cellsByProperty.TryGetValue(name, out var cellJson))
                {
                    args[i] = DeserializeValueFromJson(cellJson, p.ParameterType);
                    matched.Add(name);
                }
                else
                {
                    args[i] = p.HasDefaultValue ? p.DefaultValue : GetDefaultForType(p.ParameterType);
                }
            }

            var instance = (TRow)primary.Invoke(args);
            foreach (var binding in _schema.AllBindings)
            {
                if (binding.Property.CanWrite && !matched.Contains(binding.Property.Name) && cellsByProperty.TryGetValue(binding.Property.Name, out var cellJson))
                {
                    binding.Property.SetValue(instance, DeserializeValueFromJson(cellJson, binding.Property.PropertyType));
                }
            }
            return instance;
        }

        var emptyInstance = (TRow)primary.Invoke(null);
        foreach (var binding in _schema.AllBindings)
        {
            if (binding.Property.CanWrite && cellsByProperty.TryGetValue(binding.Property.Name, out var cellJson))
            {
                binding.Property.SetValue(emptyInstance, DeserializeValueFromJson(cellJson, binding.Property.PropertyType));
            }
        }
        return emptyInstance;
    }

    private static string SerializeValueToJson(object value)
    {
        using var ms = new MemoryStream();
        using (var writer = new Utf8JsonWriter(ms))
        {
            WriteJsonValue(writer, value);
        }
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    private static void WriteJsonValue(Utf8JsonWriter writer, object? value)
    {
        switch (value)
        {
            case null:
                writer.WriteNullValue();
                break;
            case string s:
                writer.WriteStringValue(s);
                break;
            case Enum e:
                writer.WriteStringValue(e.ToString());
                break;
            case bool b:
                writer.WriteBooleanValue(b);
                break;
            case int v:
                writer.WriteNumberValue(v);
                break;
            case long v:
                writer.WriteNumberValue(v);
                break;
            case short v:
                writer.WriteNumberValue(v);
                break;
            case byte v:
                writer.WriteNumberValue(v);
                break;
            case sbyte v:
                writer.WriteNumberValue(v);
                break;
            case uint v:
                writer.WriteNumberValue(v);
                break;
            case ulong v:
                writer.WriteNumberValue(v);
                break;
            case ushort v:
                writer.WriteNumberValue(v);
                break;
            case float v:
                writer.WriteNumberValue(v);
                break;
            case double v:
                writer.WriteNumberValue(v);
                break;
            case decimal v:
                writer.WriteNumberValue(v);
                break;
            case Guid g:
                writer.WriteStringValue(g);
                break;
            case Uri u:
                writer.WriteStringValue(u.ToString());
                break;
            case char ch:
                writer.WriteStringValue(ch.ToString());
                break;
            case DateTimeOffset dto:
                writer.WriteStringValue(dto);
                break;
            case DateTime dt:
                writer.WriteStringValue(dt.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(dt, DateTimeKind.Utc) : dt.ToUniversalTime());
                break;
            case byte[] bytes:
                writer.WriteBase64StringValue(bytes);
                break;
            case JsonElement elem:
                elem.WriteTo(writer);
                break;
            case JsonNode node:
                node.WriteTo(writer);
                break;
            case System.Collections.IDictionary dict:
                writer.WriteStartObject();
                foreach (System.Collections.DictionaryEntry entry in dict)
                {
                    writer.WritePropertyName(Convert.ToString(entry.Key, CultureInfo.InvariantCulture) ?? string.Empty);
                    WriteJsonValue(writer, entry.Value);
                }
                writer.WriteEndObject();
                break;
            case System.Collections.IEnumerable seq:
                writer.WriteStartArray();
                foreach (var item in seq)
                {
                    WriteJsonValue(writer, item);
                }
                writer.WriteEndArray();
                break;
            default:
                writer.WriteStringValue(Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty);
                break;
        }
    }

    private static object? DeserializeValueFromJson(string json, Type targetType)
    {
        using var doc = JsonDocument.Parse(json);
        return ReadJsonElement(doc.RootElement, targetType);
    }

    private static object? ReadJsonElement(JsonElement elem, Type targetType)
    {
        if (elem.ValueKind == JsonValueKind.Null)
        {
            return GetDefaultForType(targetType);
        }

        var underlying = Nullable.GetUnderlyingType(targetType) ?? targetType;
        if (underlying == typeof(string)) { return elem.GetString(); }
        if (underlying == typeof(bool)) { return elem.GetBoolean(); }
        if (underlying == typeof(int)) { return elem.GetInt32(); }
        if (underlying == typeof(long)) { return elem.GetInt64(); }
        if (underlying == typeof(short)) { return elem.GetInt16(); }
        if (underlying == typeof(byte)) { return elem.GetByte(); }
        if (underlying == typeof(sbyte)) { return elem.GetSByte(); }
        if (underlying == typeof(uint)) { return elem.GetUInt32(); }
        if (underlying == typeof(ulong)) { return elem.GetUInt64(); }
        if (underlying == typeof(ushort)) { return elem.GetUInt16(); }
        if (underlying == typeof(float)) { return elem.GetSingle(); }
        if (underlying == typeof(double)) { return elem.GetDouble(); }
        if (underlying == typeof(decimal)) { return elem.GetDecimal(); }
        if (underlying == typeof(Guid)) { return elem.GetGuid(); }
        if (underlying == typeof(DateTimeOffset)) { return elem.GetDateTimeOffset(); }
        if (underlying == typeof(DateTime)) { return elem.GetDateTime(); }
        if (underlying == typeof(Uri)) { return elem.GetString() is { } u ? new Uri(u, UriKind.RelativeOrAbsolute) : null; }
        if (underlying == typeof(char)) { return elem.GetString() is { Length: > 0 } s ? s[0] : '\0'; }
        if (underlying == typeof(byte[])) { return elem.GetBytesFromBase64(); }
        if (underlying == typeof(JsonElement)) { return elem.Clone(); }
        if (underlying.IsEnum)
        {
            return elem.ValueKind == JsonValueKind.String
                ? Enum.Parse(underlying, elem.GetString()!, ignoreCase: true)
                : Enum.ToObject(underlying, elem.GetInt32());
        }
        if (underlying == typeof(string[]))
        {
            return elem.EnumerateArray().Select(static x => x.GetString()!).ToArray();
        }
        if (underlying == typeof(int[]))
        {
            return elem.EnumerateArray().Select(static x => x.GetInt32()).ToArray();
        }
        if (underlying == typeof(long[]))
        {
            return elem.EnumerateArray().Select(static x => x.GetInt64()).ToArray();
        }
        if (underlying == typeof(double[]))
        {
            return elem.EnumerateArray().Select(static x => x.GetDouble()).ToArray();
        }
        if (underlying == typeof(Dictionary<string, string>))
        {
            var dict = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var p in elem.EnumerateObject())
            {
                dict[p.Name] = p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString() ?? string.Empty : p.Value.GetRawText();
            }
            return dict;
        }

        throw new NotSupportedException(
            $"Type '{targetType.FullName}' requires a source-generated JsonSerializerOptions passed to TypedTable<{typeof(TRow).Name}>.");
    }

    [UnconditionalSuppressMessage("Trimming", "IL2067", Justification = "Zero-initialized value-type default allocation requires no constructors.")]
    [UnconditionalSuppressMessage("Trimming", "IL2072", Justification = "Zero-initialized value-type default allocation requires no constructors.")]
    private static object? GetDefaultForType(Type type)
        => type.IsValueType && Nullable.GetUnderlyingType(type) is null
            ? System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(type)
            : null;

    private sealed record ColumnBinding(PropertyInfo Property, string ColumnName, string ColumnType);

    private sealed class RowSchema
    {
        private RowSchema(
            TableDefinition definition,
            ColumnBinding keyProperty,
            ColumnBinding[] valueProperties,
            ColumnBinding[] allBindings,
            Dictionary<string, ColumnBinding> byColumnName)
        {
            Definition = definition;
            KeyProperty = keyProperty;
            ValueProperties = valueProperties;
            AllBindings = allBindings;
            ByColumnName = byColumnName;
        }

        public TableDefinition Definition { get; }
        public ColumnBinding KeyProperty { get; }
        public ColumnBinding[] ValueProperties { get; }
        public ColumnBinding[] AllBindings { get; }
        public Dictionary<string, ColumnBinding> ByColumnName { get; }

        public static RowSchema Build([DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] Type type)
        {
            var properties = type
                .GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(static p => p.CanRead && p.GetIndexParameters().Length == 0 && p.GetCustomAttribute<JsonIgnoreAttribute>() is null)
                .ToArray();

            if (properties.Length == 0)
            {
                throw new InvalidOperationException($"Row type {type.Name} has no readable public properties.");
            }

            var markedKeys = properties.Where(static p => p.GetCustomAttribute<TableKeyAttribute>() is not null).ToArray();
            if (markedKeys.Length > 1)
            {
                throw new InvalidOperationException($"Row type {type.Name} has multiple [TableKey] properties; mark exactly one.");
            }

            var keyProp = markedKeys.Length == 1
                ? markedKeys[0]
                : properties.FirstOrDefault(static p => string.Equals(p.Name, "Id", StringComparison.OrdinalIgnoreCase))
                    ?? properties.FirstOrDefault(static p => string.Equals(p.Name, "Key", StringComparison.OrdinalIgnoreCase))
                    ?? throw new InvalidOperationException($"Row type {type.Name} must declare a [TableKey] property (or an Id/Key property).");

            var bindings = new List<ColumnBinding>(properties.Length);
            var columns = new List<TableColumn>(properties.Length);
            var byColumn = new Dictionary<string, ColumnBinding>(StringComparer.Ordinal);
            ColumnBinding? keyBinding = null;
            var valueBindings = new List<ColumnBinding>(properties.Length - 1);

            foreach (var prop in properties)
            {
                var colName = ToSnakeCase(prop.Name);
                var colType = MapColumnType(prop.PropertyType);
                var binding = new ColumnBinding(prop, colName, colType);
                bindings.Add(binding);
                columns.Add(new TableColumn(colName, colType));
                byColumn[colName] = binding;

                if (prop == keyProp)
                {
                    keyBinding = binding;
                }
                else
                {
                    valueBindings.Add(binding);
                }
            }

            var definition = new TableDefinition([.. columns], [keyBinding!.ColumnName]);
            return new RowSchema(definition, keyBinding, [.. valueBindings], [.. bindings], byColumn);
        }

        private static string MapColumnType(Type propertyType)
        {
            var type = Nullable.GetUnderlyingType(propertyType) ?? propertyType;
            if (type == typeof(string) || type == typeof(Guid) || type == typeof(char) || type == typeof(Uri) || type.IsEnum)
            {
                return "text";
            }
            if (type == typeof(bool))
            {
                return "boolean";
            }
            if (type == typeof(DateTimeOffset) || type == typeof(DateTime))
            {
                return "timestamptz";
            }
            if (type == typeof(int) || type == typeof(long) || type == typeof(short) || type == typeof(byte)
                || type == typeof(sbyte) || type == typeof(uint) || type == typeof(ulong) || type == typeof(ushort)
                || type == typeof(float) || type == typeof(double) || type == typeof(decimal))
            {
                return "number";
            }
            return "jsonb";
        }

        private static string ToSnakeCase(string name)
        {
            var sb = new StringBuilder(name.Length + 4);
            for (var i = 0; i < name.Length; i++)
            {
                var c = name[i];
                if (char.IsUpper(c))
                {
                    if (i > 0 && name[i - 1] != '_' && (char.IsLower(name[i - 1]) || (i + 1 < name.Length && char.IsLower(name[i + 1]))))
                    {
                        sb.Append('_');
                    }
                    sb.Append(char.ToLowerInvariant(c));
                }
                else
                {
                    sb.Append(c);
                }
            }
            return sb.ToString();
        }
    }
}
