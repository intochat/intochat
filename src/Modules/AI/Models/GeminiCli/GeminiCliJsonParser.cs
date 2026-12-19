using System.Text.Json;
using Microsoft.Extensions.AI;

namespace IntoChat.OS.Modules.AI.Models.GeminiCli;

internal static class GeminiCliJsonParser
{
    internal static ChatResponse ParseResponse(string stdout, string? fallbackModelId)
    {
        if (string.IsNullOrWhiteSpace(stdout))
        {
            return CreateTextResponse(string.Empty, fallbackModelId);
        }

        var jsonSlice = ExtractJsonObject(stdout);
        if (jsonSlice is null)
        {
            return CreateTextResponse(stdout.Trim(), fallbackModelId);
        }

        try
        {
            using var doc = JsonDocument.Parse(jsonSlice);
            return ParseJsonElement(doc.RootElement, stdout, fallbackModelId);
        }
        catch (JsonException)
        {
            return CreateTextResponse(stdout.Trim(), fallbackModelId);
        }
    }

    internal static bool TryReadErrorMessage(JsonElement root, out string? errorMessage)
    {
        errorMessage = null;
        if (!root.TryGetProperty("error", out var errorProp))
        {
            return false;
        }

        errorMessage = errorProp.ValueKind switch
        {
            JsonValueKind.String => errorProp.GetString(),
            JsonValueKind.Object => ReadStringProperty(errorProp, "message") ?? errorProp.GetRawText(),
            _ => null,
        };
        return !string.IsNullOrWhiteSpace(errorMessage);
    }

    internal static UsageDetails? ExtractUsage(JsonElement root)
    {
        if (root.TryGetProperty("stats", out var stats) && stats.ValueKind == JsonValueKind.Object)
        {
            if (TryReadUsageObject(stats, out var directStatsUsage))
            {
                return directStatsUsage;
            }

            if (stats.TryGetProperty("models", out var models) && models.ValueKind == JsonValueKind.Object)
            {
                return ExtractModelsUsage(models);
            }
        }

        if (root.TryGetProperty("usage", out var usageProp) && usageProp.ValueKind == JsonValueKind.Object
            && TryReadUsageObject(usageProp, out var usage))
        {
            return usage;
        }

        return null;
    }

    internal static string? ReadStringProperty(JsonElement element, string name)
        => element.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString()
            : null;

    private static ChatResponse ParseJsonElement(JsonElement root, string stdout, string? fallbackModelId)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return CreateTextResponse(stdout.Trim(), fallbackModelId);
        }

        if (TryReadErrorMessage(root, out var errorMessage))
        {
            throw new InvalidOperationException($"Gemini CLI returned an error: {errorMessage}");
        }

        var text = ReadStringProperty(root, "response")
            ?? ReadStringProperty(root, "text")
            ?? ReadStringProperty(root, "content")
            ?? ReadStringProperty(root, "message")
            ?? string.Empty;

        var responseId = ReadStringProperty(root, "session_id")
            ?? ReadStringProperty(root, "response_id")
            ?? ReadStringProperty(root, "id");

        return new ChatResponse(new ChatMessage(ChatRole.Assistant, text))
        {
            ResponseId = responseId,
            ModelId = ReadStringProperty(root, "model") ?? fallbackModelId,
            FinishReason = ChatFinishReason.Stop,
            Usage = ExtractUsage(root),
        };
    }

    private static ChatResponse CreateTextResponse(string text, string? modelId)
        => new(new ChatMessage(ChatRole.Assistant, text))
        {
            ModelId = modelId,
            FinishReason = ChatFinishReason.Stop,
        };

    private static string? ExtractJsonObject(string stdout)
    {
        var start = stdout.IndexOf('{');
        var end = stdout.LastIndexOf('}');
        return start >= 0 && end > start ? stdout[start..(end + 1)] : null;
    }

    private static UsageDetails? ExtractModelsUsage(JsonElement models)
    {
        long inputTotal = 0;
        long outputTotal = 0;
        long totalTokens = 0;
        var found = false;

        foreach (var modelProp in models.EnumerateObject())
        {
            if (modelProp.Value.ValueKind == JsonValueKind.Object
                && modelProp.Value.TryGetProperty("tokens", out var tokens)
                && tokens.ValueKind == JsonValueKind.Object)
            {
                var input = ReadInt64Property(tokens, "prompt") ?? ReadInt64Property(tokens, "input") ?? 0;
                var output = ReadInt64Property(tokens, "candidates") ?? ReadInt64Property(tokens, "output") ?? 0;
                inputTotal += input;
                outputTotal += output;
                totalTokens += ReadInt64Property(tokens, "total") ?? (input + output);
                found = true;
            }
        }

        return found
            ? new UsageDetails { InputTokenCount = inputTotal, OutputTokenCount = outputTotal, TotalTokenCount = totalTokens }
            : null;
    }

    private static bool TryReadUsageObject(JsonElement element, out UsageDetails? usage)
    {
        var input = ReadInt64Property(element, "input_tokens") ?? ReadInt64Property(element, "prompt_tokens") ?? ReadInt64Property(element, "input");
        var output = ReadInt64Property(element, "output_tokens") ?? ReadInt64Property(element, "completion_tokens") ?? ReadInt64Property(element, "output");
        var total = ReadInt64Property(element, "total_tokens") ?? ReadInt64Property(element, "total");

        if (input is null && output is null && total is null)
        {
            usage = null;
            return false;
        }

        usage = new UsageDetails
        {
            InputTokenCount = input,
            OutputTokenCount = output,
            TotalTokenCount = total ?? ((input ?? 0) + (output ?? 0)),
        };
        return true;
    }

    private static long? ReadInt64Property(JsonElement element, string name)
        => element.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.Number && prop.TryGetInt64(out var value)
            ? value
            : null;
}
