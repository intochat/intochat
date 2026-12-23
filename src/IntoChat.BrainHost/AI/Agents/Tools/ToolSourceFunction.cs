using System.Buffers;
using System.Text;
using System.Text.Json;
using IntoChat.Access;
using IntoChat.Provisioning.Security;
using Microsoft.Extensions.AI;

namespace IntoChat.Modules.AI.Agents.Tools;

internal sealed class ToolSourceFunction(
    string contractName,
    string sourceKey,
    string rawToolName,
    string functionName,
    string description,
    JsonElement jsonSchema,
    CallerAuthority? edge,
    string conversation,
    Func<string, string, string, string, CancellationToken, Task<JsonElement?>> call) : AIFunction
{
    public string ContractName => contractName;
    public override string Name => functionName;
    public override string Description => description;
    public override JsonElement JsonSchema => jsonSchema;

    protected override async ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken)
    {
        var payload = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (arguments is not null)
        {
            foreach (var entry in arguments)
            {
                payload[entry.Key] = entry.Value;
            }
        }

        var runPayload = SerializeRunPayload(rawToolName, ContractTool.SerializeArguments(payload));
        return await AgentTools.Marked(edge, conversation, async () =>
        {
            var raw = await call(contractName, sourceKey, "Run", runPayload, cancellationToken).ConfigureAwait(false);
            if (raw is not { ValueKind: JsonValueKind.Object } obj)
            {
                return UntrustedText.Fence(SourceUri(sourceKey), string.Empty);
            }

            var isError = ToolSourceTools.TryGetProperty(obj, "isError", "IsError", out var errEl) && errEl.ValueKind == JsonValueKind.True;
            var text = ToolSourceTools.GetString(obj, "text", "Text") ?? string.Empty;
            return isError ? new { isError = true, message = text } : UntrustedText.Fence(SourceUri(sourceKey), text);
        }).ConfigureAwait(false);
    }

    private static string SerializeRunPayload(string tool, string argumentsJson)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("tool", tool);
            writer.WriteString("arguments", argumentsJson);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    private static Uri SourceUri(string key)
    {
        var segment = ToolSourceTools.LastSegment(key);
        if (Uri.TryCreate("mcp://" + segment, UriKind.Absolute, out var uri) && !string.IsNullOrWhiteSpace(uri.Host))
        {
            return uri;
        }

        var safe = new string([.. segment.Select(static c => char.IsAsciiLetterOrDigit(c) || c == '-' ? char.ToLowerInvariant(c) : '-')]).Trim('-');
        return new Uri("mcp://" + (safe.Length == 0 ? "mcp" : safe));
    }
}
