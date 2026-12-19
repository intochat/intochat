using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Components;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.Units;
using IntoChat.OS.Host.Primitives;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.Postgres.Tables;

internal static class TablePolicy
{
    public static string PhysicalName(string scope, string key)
        => "dbt_" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(scope + "\0" + key)))[..56];

    public static void Identifier(string name)
    {
        if (string.IsNullOrEmpty(name) || name.Length > 63 || !(char.IsAsciiLetter(name[0]) || name[0] == '_')
            || !name.All(static c => char.IsAsciiLetterOrDigit(c) || c == '_'))
        {
            throw new PostgresQueryException("Identifiers must contain 1–63 ASCII letters, digits or underscores and must not start with a digit.");
        }
    }

    public static string SqlType(string type) => type switch
    {
        "text" => "text",
        "number" => "numeric",
        "boolean" => "boolean",
        "timestamptz" => "timestamptz",
        "jsonb" => "jsonb",
        _ => throw new PostgresQueryException("Column type must be text, number, boolean, timestamptz or jsonb.")
    };

    public static TableDefinition Validate(TableDefinition definition)
    {
        if (definition?.Columns is not { Length: > 0 and <= 32 } || definition.PrimaryKey is not { Length: > 0 })
        {
            throw new PostgresQueryException("Provide 1–32 columns and at least one primary-key column.");
        }
        foreach (var column in definition.Columns)
        {
            if (column is null) { throw new PostgresQueryException("Columns cannot be null."); }
            Identifier(column.Name);
            _ = SqlType(column.Type);
        }
        if (definition.Columns.Select(static c => c.Name).Distinct(StringComparer.Ordinal).Count() != definition.Columns.Length
            || definition.PrimaryKey.Distinct(StringComparer.Ordinal).Count() != definition.PrimaryKey.Length
            || definition.PrimaryKey.Any(k => !definition.Columns.Any(c => c.Name == k)))
        {
            throw new PostgresQueryException("Column names and primary keys must be unique; primary keys must name defined columns.");
        }
        return new([.. definition.Columns.OrderBy(static c => c.Name, StringComparer.Ordinal)], [.. definition.PrimaryKey.Order(StringComparer.Ordinal)]);
    }

    public static bool Compatible(TableDefinition left, TableDefinition right)
        => left.Columns.SequenceEqual(right.Columns) && left.PrimaryKey.SequenceEqual(right.PrimaryKey);

    public static TableValue[] Values(TableDefinition definition, TableValue[] values, bool key)
    {
        var columns = definition.Columns.Where(c => definition.PrimaryKey.Contains(c.Name) == key).ToArray();
        if (values is null || values.Length != columns.Length || values.Any(static v => v is null)
            || values.Select(static v => v.Column).Distinct(StringComparer.Ordinal).Count() != values.Length)
        {
            throw new PostgresQueryException("Supply every key column separately and every non-key column exactly once.");
        }
        return columns.Select(c => ValidateColumnValue(c, values, key)).ToArray();
    }

    private static TableValue ValidateColumnValue(TableColumn column, TableValue[] values, bool key)
    {
        var value = values.SingleOrDefault(v => v.Column == column.Name)
            ?? throw new PostgresQueryException("Values must name the defined columns.");
        if (value.Json is null || value.Json.Length > 1_000_000) { throw new PostgresQueryException("Each value must be valid JSON of at most 1 MB."); }
        try
        {
            using var document = JsonDocument.Parse(value.Json);
            var el = document.RootElement;
            var valid = el.ValueKind == JsonValueKind.Null ? !key : column.Type switch
            {
                "text" => el.ValueKind == JsonValueKind.String,
                "number" => el.ValueKind == JsonValueKind.Number,
                "boolean" => el.ValueKind is JsonValueKind.True or JsonValueKind.False,
                "timestamptz" => IsValidTimestamp(el),
                "jsonb" => true,
                _ => false,
            };
            if (!valid) { throw new PostgresQueryException($"Value for {column.Name} must match {column.Type}; keys cannot be null and timestamps require a timezone."); }
            return value;
        }
        catch (JsonException) { throw new PostgresQueryException("Values must contain valid JSON."); }
    }

    private static bool IsValidTimestamp(JsonElement el) => el.ValueKind == JsonValueKind.String
        && el.GetString() is { Length: > 10 } s
        && DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out _)
        && (s.EndsWith('Z') || s[10..].Contains('+') || s[10..].Contains('-'));
}

internal static class TablesSlot
{
    public const string Name = AppTablesSlot.Name;

    public static Task<string?> BoundConnection(IServiceProvider services, TableOwner owner)
    {
        ArgumentNullException.ThrowIfNull(services);
        return new AppTablesSlot(services).BoundConnection(owner);
    }
}

internal sealed class AppTablesSlot(IServiceProvider services)
{
    public const string Name = "tables";

    public async Task<string?> BoundConnection(TableOwner owner)
    {
        if (!TryResolveApp(owner, out var brain, out var componentAlias)) { return null; }
        var installs = GetNeuron<IInstalls>(new NeuronId(brain, "synapse.installs", "default"));
        var record = await installs.Describe(componentAlias, CancellationToken.None).ConfigureAwait(false);
        if (record is null) { return null; }
        foreach (var binding in record.EffectiveBindings())
        {
            if (string.Equals(binding.Slot, Name, StringComparison.Ordinal)
                && binding.Target is BindingTarget.Connection { ConnectionKey: { Length: > 0 } key })
            {
                return ConnectionKeys.Is(key) ? key : ConnectionKeys.For(owner.BrainId, "postgres", key);
            }
        }
        return null;
    }

    private T GetNeuron<T>(NeuronId id) where T : class
        => services.GetService<INeuronProxies>() is { } proxies ? proxies.Get<T>(id) : SiloNeurons.Get<T>(services, id);

    private static bool TryResolveApp(TableOwner owner, out BrainId brain, out string componentAlias)
    {
        brain = new BrainId(owner.BrainId);
        if (AppRef.TryParse(brain, owner.AppId, out var appRef)) { componentAlias = "app." + appRef.Name; return true; }
        if (owner.AppId.StartsWith("app.", StringComparison.Ordinal) && AppRef.TryOf(brain, owner.AppId["app.".Length..], out _))
        {
            componentAlias = owner.AppId;
            return true;
        }
        componentAlias = string.Empty;
        return false;
    }
}
