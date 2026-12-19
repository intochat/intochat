using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DigitalBrain.Access;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Agents.Tools;

internal static partial class ToolSourceSchemaHelper
{
    private const int MaxToolNameLength = 64;
    private const int MaxDescriptionLength = 1_000;

    internal static string NameOf(string sourceKey, string tool)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(tool);
        var serverSnake = ToSnakeCase(LastSegment(sourceKey));
        var toolSnake = ToSnakeCase(tool);
        var combined = serverSnake.Length == 0 ? toolSnake : toolSnake.Length == 0 ? serverSnake : serverSnake + "_" + toolSnake;
        if (combined.Length <= MaxToolNameLength)
        {
            return combined;
        }

        var suffix = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(combined)).AsSpan(0, 3));
        return combined[..57] + "_" + suffix;
    }

    internal static string LastSegment(string key)
    {
        var trimmed = key.TrimEnd('/');
        var slash = trimmed.LastIndexOf('/');
        return slash >= 0 ? trimmed[(slash + 1)..] : trimmed;
    }

    internal static bool TryGetProperty(JsonElement obj, string camel, string pascal, out JsonElement value)
        => obj.TryGetProperty(camel, out value) || obj.TryGetProperty(pascal, out value);

    internal static string? GetString(JsonElement obj, string camel, string pascal)
        => TryGetProperty(obj, camel, pascal, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    internal static async Task AppendToolsFromSourceAsync(
        Func<string, string, string, string, CancellationToken, Task<JsonElement?>> call,
        string contractName,
        string sourceKey,
        EdgeAuthority? edge,
        string conversation,
        HashSet<string> seenNames,
        List<AIFunction> tools,
        CancellationToken ct,
        ILogger log)
    {
        JsonElement? rawSet;
        try
        {
            rawSet = await call(contractName, sourceKey, "Tools", "{}", ct).ConfigureAwait(false);
        }
        catch (Exception error) when (error is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            LogReadToolsFromSourceFailed(log, error, sourceKey);
            return;
        }

        if (rawSet is not { ValueKind: JsonValueKind.Object } setObj || !TryGetProperty(setObj, "tools", "Tools", out var toolsEl) || toolsEl.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        foreach (var entry in toolsEl.EnumerateArray())
        {
            AddToolEntry(entry, call, contractName, sourceKey, edge, conversation, seenNames, tools, log);
        }
    }

    private static void AddToolEntry(
        JsonElement entry,
        Func<string, string, string, string, CancellationToken, Task<JsonElement?>> call,
        string contractName,
        string sourceKey,
        EdgeAuthority? edge,
        string conversation,
        HashSet<string> seenNames,
        List<AIFunction> tools,
        ILogger log)
    {
        if (entry.ValueKind != JsonValueKind.Object || GetString(entry, "name", "Name") is not { Length: > 0 } rawName)
        {
            return;
        }

        var toolName = NameOf(sourceKey, rawName);
        if (!seenNames.Add(toolName))
        {
            return;
        }

        var description = ClipDescription(GetString(entry, "description", "Description") ?? string.Empty);
        var schema = ParseSchema(GetString(entry, "inputSchema", "InputSchema"), log);
        tools.Add(new ToolSourceFunction(contractName, sourceKey, rawName, toolName, description, schema, edge, conversation, call));
    }

    private static string ToSnakeCase(string raw)
    {
        var sb = new StringBuilder(raw.Length + 4);
        var prevUnderscore = true;
        for (var i = 0; i < raw.Length; i++)
        {
            AppendSnakeChar(sb, raw, i, ref prevUnderscore);
        }

        while (sb.Length > 0 && sb[^1] == '_')
        {
            sb.Length--;
        }

        return sb.ToString();
    }

    private static void AppendSnakeChar(StringBuilder sb, string raw, int i, ref bool prevUnderscore)
    {
        var c = raw[i];
        if (!char.IsAsciiLetterOrDigit(c))
        {
            if (!prevUnderscore)
            {
                sb.Append('_');
                prevUnderscore = true;
            }

            return;
        }

        if (char.IsAsciiLetterUpper(c))
        {
            var prevLower = i > 0 && (char.IsAsciiLetterLower(raw[i - 1]) || char.IsAsciiDigit(raw[i - 1]));
            var nextLower = i + 1 < raw.Length && char.IsAsciiLetterLower(raw[i + 1]);
            var prevUpper = i > 0 && char.IsAsciiLetterUpper(raw[i - 1]);
            if (!prevUnderscore && (prevLower || (prevUpper && nextLower)))
            {
                sb.Append('_');
            }

            sb.Append(char.ToLowerInvariant(c));
        }
        else
        {
            sb.Append(c);
        }

        prevUnderscore = false;
    }

    private static string ClipDescription(string description)
    {
        var trimmed = description.Trim();
        return trimmed.Length <= MaxDescriptionLength ? trimmed : trimmed[..MaxDescriptionLength];
    }

    private static JsonElement ParseSchema(string? schemaJson, ILogger log)
    {
        if (!string.IsNullOrWhiteSpace(schemaJson))
        {
            try
            {
                using var doc = JsonDocument.Parse(schemaJson);
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    return doc.RootElement.Clone();
                }
            }
            catch (JsonException error)
            {
                LogParseToolSourceSchemaFailed(log, error);
            }
        }

        using var fallback = JsonDocument.Parse("""{"type":"object","properties":{}}""");
        return fallback.RootElement.Clone();
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Swallowed failure: reading tools from source {SourceKey}")]
    private static partial void LogReadToolsFromSourceFailed(ILogger logger, Exception error, string sourceKey);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Swallowed failure: parsing tool source input schema; falling back to empty object schema")]
    private static partial void LogParseToolSourceSchemaFailed(ILogger logger, Exception error);
}
