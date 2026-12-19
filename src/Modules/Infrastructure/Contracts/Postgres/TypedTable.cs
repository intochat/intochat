using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace IntoChat.OS.Modules.Postgres.Tables;

[AttributeUsage(AttributeTargets.Property)]
public sealed class TableKeyAttribute : Attribute;

public interface ITable<TRow> where TRow : class
{
    TableDefinition Definition { get; }
    Task<AcceptedTable> Define();
    Task<bool> Upsert(TRow row);
    Task<TRow?> Read(string key);
    Task<bool> Delete(string key);
    Task<IReadOnlyList<TRow>> Page(int skip = 0, int take = 50);
}

public static class TypedTableExtensions
{
    public static ITable<TRow> Typed<TRow>(this ITable table, JsonTypeInfo<TRow> jsonTypeInfo)
        where TRow : class
        => new TypedTable<TRow>(table, jsonTypeInfo);
}

[JsonSerializable(typeof(string))]
internal sealed partial class TypedTableStringJsonContext : JsonSerializerContext;

public sealed class TypedTable<TRow> : ITable<TRow> where TRow : class
{
    private readonly ITable _table;
    private readonly JsonTypeInfo<TRow> _jsonTypeInfo;
    private readonly RowBinding[] _bindings;
    private readonly RowBinding _keyBinding;
    private readonly Dictionary<string, RowBinding> _byColumn;

    public TypedTable(ITable table, JsonTypeInfo<TRow> jsonTypeInfo)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(jsonTypeInfo);
        _table = table;
        _jsonTypeInfo = jsonTypeInfo;
        (_bindings, _keyBinding, _byColumn, Definition) = BuildSchema(jsonTypeInfo);
    }

    public TableDefinition Definition { get; }

    public Task<AcceptedTable> Define() => _table.Define(Definition);

    public Task<bool> Upsert(TRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        var root = JsonSerializer.SerializeToElement(row, _jsonTypeInfo);
        var keyVal = ExtractCell(_keyBinding, root);
        var values = new List<TableValue>(_bindings.Length - 1);
        foreach (var b in _bindings)
        {
            if (b != _keyBinding) { values.Add(ExtractCell(b, root)); }
        }
        return _table.Upsert([keyVal], [.. values]);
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
        for (var i = 0; i < rows.Length; i++) { result[i] = Deserialize(rows[i]); }
        return result;
    }

    private TableValue EncodeKey(string key)
    {
        var json = _keyBinding.ColumnType == "number"
            ? key
            : JsonSerializer.Serialize(key, TypedTableStringJsonContext.Default.String);
        return new TableValue(_keyBinding.ColumnName, json);
    }

    private static TableValue ExtractCell(RowBinding binding, JsonElement root)
        => root.TryGetProperty(binding.JsonName, out var prop)
            ? new TableValue(binding.ColumnName, prop.GetRawText())
            : new TableValue(binding.ColumnName, "null");

    private TRow Deserialize(TableValue[] row)
    {
        using var ms = new MemoryStream();
        using (var writer = new Utf8JsonWriter(ms))
        {
            writer.WriteStartObject();
            foreach (var cell in row)
            {
                if (!_byColumn.TryGetValue(cell.Column, out var binding)) { continue; }
                writer.WritePropertyName(binding.JsonName);
                using var doc = JsonDocument.Parse(cell.Json);
                doc.RootElement.WriteTo(writer);
            }
            writer.WriteEndObject();
        }
        return JsonSerializer.Deserialize(ms.ToArray(), _jsonTypeInfo)
            ?? throw new InvalidOperationException($"Failed to deserialize row of type {typeof(TRow).Name}.");
    }

    private sealed record RowBinding(string JsonName, string PropertyName, string ColumnName, string ColumnType, bool IsKey);

    private static (RowBinding[], RowBinding, Dictionary<string, RowBinding>, TableDefinition) BuildSchema(JsonTypeInfo<TRow> typeInfo)
    {
        var props = typeInfo.Properties.Where(static p => p.Get is not null).ToArray();
        if (props.Length == 0) { throw new InvalidOperationException($"Row type {typeof(TRow).Name} has no readable JSON properties."); }
        var list = props.Select(static p => new RowBinding(
            p.Name,
            p.Name,
            ToSnakeCase(p.Name),
            MapColumnType(p.PropertyType),
            p.AttributeProvider?.IsDefined(typeof(TableKeyAttribute), false) == true)).ToArray();
        var marked = list.Where(static b => b.IsKey).ToArray();
        if (marked.Length > 1) { throw new InvalidOperationException($"Row type {typeof(TRow).Name} has multiple [TableKey] properties; mark exactly one."); }
        var key = marked.Length == 1
            ? marked[0]
            : list.FirstOrDefault(static b => string.Equals(b.PropertyName, "id", StringComparison.OrdinalIgnoreCase))
                ?? list.FirstOrDefault(static b => string.Equals(b.PropertyName, "key", StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException($"Row type {typeof(TRow).Name} must declare a [TableKey] property (or an Id/Key property).");
        var byCol = list.ToDictionary(static b => b.ColumnName, StringComparer.Ordinal);
        var def = new TableDefinition([.. list.Select(static b => new TableColumn(b.ColumnName, b.ColumnType))], [key.ColumnName]);
        return (list, key, byCol, def);
    }

    private static string MapColumnType(Type propertyType)
    {
        var type = Nullable.GetUnderlyingType(propertyType) ?? propertyType;
        if (type == typeof(string) || type == typeof(Guid) || type == typeof(char) || type == typeof(Uri) || type.IsEnum) { return "text"; }
        if (type == typeof(bool)) { return "boolean"; }
        if (type == typeof(DateTimeOffset) || type == typeof(DateTime)) { return "timestamptz"; }
        if (type == typeof(int) || type == typeof(long) || type == typeof(short) || type == typeof(byte)
            || type == typeof(sbyte) || type == typeof(uint) || type == typeof(ulong) || type == typeof(ushort)
            || type == typeof(float) || type == typeof(double) || type == typeof(decimal)) { return "number"; }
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
                if (i > 0 && name[i - 1] != '_' && (char.IsLower(name[i - 1]) || (i + 1 < name.Length && char.IsLower(name[i + 1])))) { _ = sb.Append('_'); }
                _ = sb.Append(char.ToLowerInvariant(c));
            }
            else { _ = sb.Append(c); }
        }
        return sb.ToString();
    }
}
