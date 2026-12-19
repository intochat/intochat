using System.Text.Json;
using DigitalBrain.Access;
using DigitalBrain.Contracts;
using DigitalBrain.Runtime.Http.Surface;
using Microsoft.Extensions.AI;

namespace IntoChat.OS.Modules.AI.Agents.Tools;

internal sealed class ContractTool : AIFunction
{
    private static readonly string[] RelativeKeyPrefixes =
    [
        "code-orchestration/", "connection/", "diagnostics/", "apps/", "context/", "runs/", "flows/", "roslyn/", "ino/", "custom/", "skills/",
    ];

    private static readonly IReadOnlyDictionary<string, object?> NoAdditionalProperties = new Dictionary<string, object?>();
    private static readonly IReadOnlyDictionary<string, object?> CoreToolAdditionalProperties = new AdditionalPropertiesDictionary { [AgentToolSet.CoreToolProperty] = true };

    private readonly Func<string, string, string, string, CancellationToken, Task<object?>> _invoke;
    private readonly JsonElement _jsonSchema;
    private readonly IReadOnlyDictionary<string, object?> _additionalProperties;

    public ContractTool(ToolSchema schema, Func<string, string, string, string, CancellationToken, Task<JsonElement?>> call)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(call);
        Schema = schema;
        _jsonSchema = ParseSchema(schema.ParametersJson);
        _additionalProperties = NoAdditionalProperties;
        _invoke = async (contract, key, method, arguments, ct) =>
            (object?)await call(contract, key, method, arguments, ct).ConfigureAwait(false) ?? new { ok = true };
    }

    internal ContractTool(ToolSchema schema, EdgeAuthority? edge, NeuronSurface surface, string conversation, bool coreTool = false)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(surface);
        Schema = schema;
        _jsonSchema = ParseSchema(schema.ParametersJson);
        _additionalProperties = coreTool ? CoreToolAdditionalProperties : NoAdditionalProperties;
        _invoke = async (contract, key, method, arguments, ct) =>
            await AgentTools.Marked(
                edge,
                conversation,
                async () => (object?)await surface.Call(contract, key, method, arguments, ct).ConfigureAwait(false) ?? new { ok = true }).ConfigureAwait(false);
    }

    public ToolSchema Schema { get; }

    public override IReadOnlyDictionary<string, object?> AdditionalProperties => _additionalProperties;

    public override string Name => Schema.Name;

    public override string Description => Schema.Description;

    public override JsonElement JsonSchema => _jsonSchema;

    protected override async ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken)
    {
        var (payload, rawKey) = ExtractPayloadAndKey(arguments);
        if (!TryResolveKey(rawKey, out var key, out var errorResult))
        {
            return errorResult;
        }

        return await _invoke(Schema.Contract, key, Schema.Method, SerializeArguments(payload), cancellationToken).ConfigureAwait(false);
    }

    internal static string SerializeArguments(Dictionary<string, object?> payload)
        => AiToolArgumentsJson.SerializeObjectMap(payload);

    private (Dictionary<string, object?> Payload, string? RawKey) ExtractPayloadAndKey(AIFunctionArguments arguments)
    {
        var payload = new Dictionary<string, object?>(StringComparer.Ordinal);
        string? rawKey = null;
        if (arguments is null)
        {
            return (payload, rawKey);
        }

        foreach (var entry in arguments)
        {
            if (Schema.DefaultKey is null && string.Equals(entry.Key, "key", StringComparison.OrdinalIgnoreCase))
            {
                rawKey = ExtractString(entry.Value);
                continue;
            }

            payload[entry.Key] = entry.Value;
        }

        return (payload, rawKey);
    }

    private bool TryResolveKey(string? rawKey, out string key, out object? errorResult)
    {
        if (Schema.DefaultKey is { } defaultKey)
        {
            key = defaultKey.StartsWith("{brain}/", StringComparison.OrdinalIgnoreCase) ? defaultKey : "{brain}/" + defaultKey;
            errorResult = null;
            return true;
        }

        if (string.IsNullOrWhiteSpace(rawKey))
        {
            var hint = string.IsNullOrWhiteSpace(Schema.KeyPattern) ? string.Empty : $" (e.g. {Schema.KeyPattern})";
            key = string.Empty;
            errorResult = new { isError = true, message = $"Tool '{Schema.Name}' requires a 'key' argument{hint}." };
            return false;
        }

        key = NormalizeKey(rawKey.Trim(), Schema.KeyPattern);
        errorResult = null;
        return true;
    }

    private static string NormalizeKey(string key, string? keyPattern)
    {
        if (key.StartsWith("{brain}/", StringComparison.OrdinalIgnoreCase)
            || key.StartsWith("{brainScope}/", StringComparison.OrdinalIgnoreCase)
            || key.StartsWith('@'))
        {
            return key;
        }

        var trimmed = key.TrimStart('/');
        if (!string.IsNullOrWhiteSpace(keyPattern))
        {
            var slash = keyPattern.IndexOf('/');
            var patternHead = slash > 0 ? keyPattern[..(slash + 1)] : keyPattern;
            if (trimmed.StartsWith(patternHead, StringComparison.OrdinalIgnoreCase)
                || string.Equals(trimmed, keyPattern, StringComparison.OrdinalIgnoreCase))
            {
                return "{brain}/" + trimmed;
            }
        }

        return !trimmed.Contains('/', StringComparison.Ordinal) || RelativeKeyPrefixes.Any(prefix => trimmed.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            ? "{brain}/" + trimmed
            : trimmed;
    }

    private static string? ExtractString(object? value) => value switch
    {
        string text => text,
        JsonElement { ValueKind: JsonValueKind.String } element => element.GetString(),
        _ => value?.ToString(),
    };

    private static JsonElement ParseSchema(string parametersJson)
    {
        using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(parametersJson) ? """{"type":"object","properties":{}}""" : parametersJson);
        return document.RootElement.Clone();
    }
}
