using System.Text.Json;

namespace IntoChat.OS.Modules.Cli;

public sealed class AntigravityAgent(ICliExecutor cli, IAntigravityStreamPool? streamPool = null) : IExternalAgent
{
    public const string BinaryName = "agy";
    internal const int MaxInlinePromptChars = 8_000;
    private readonly ICliExecutor _cli = cli ?? throw new ArgumentNullException(nameof(cli));
    private readonly IAntigravityStreamPool? _streamPool = streamPool;

    public async Task<AgentReply> RunTurnAsync(AgentTurn turn, string? conversationId = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(turn);
        if (_streamPool is not null)
        {
            return await _streamPool.RunTurnAsync(turn, conversationId, onDelta: null, ct).ConfigureAwait(false);
        }

        var useStreamStdin = turn.Prompt is { Length: > MaxInlinePromptChars };
        var args = useStreamStdin ? BuildStreamArguments(turn, conversationId) : BuildArguments(turn, conversationId);
        var stdin = useStreamStdin ? BuildStreamInputLine(turn.Prompt) : null;
        var result = await _cli.ExecuteAsync(
            new CliCommandRequest(BinaryName, args, turn.WorkingDirectory, turn.TimeoutSeconds, MaxOutputChars: 4_194_304, StandardInput: stdin),
            ct).ConfigureAwait(false);
        return AntigravityJson.Parse(result);
    }

    internal Task EvictWarmSessionAsync(string? conversationId)
        => _streamPool is not null ? _streamPool.EvictSessionAsync(conversationId) : Task.CompletedTask;

    internal static string[] BuildStreamArguments(AgentTurn turn, string? conversationId)
    {
        ArgumentNullException.ThrowIfNull(turn);
        ArgumentException.ThrowIfNullOrWhiteSpace(turn.Prompt);
        var args = new List<string> { "--input-format", "stream-json", "--output-format", "stream-json", "-p", string.Empty, "--disable-slash-commands" };
        AppendFlag(args, "--model", NormalizeModel(turn.Model, turn.Effort));
        AppendFlag(args, "--effort", turn.Effort);
        AppendFlag(args, "--conversation", conversationId);
        return [.. args];
    }

    internal static string BuildStreamInputLine(string prompt)
    {
        using var ms = new MemoryStream();
        using (var writer = new Utf8JsonWriter(ms))
        {
            writer.WriteStartObject();
            writer.WriteString("event", "user");
            writer.WritePropertyName("message");
            writer.WriteStartObject();
            writer.WriteString("role", "user");
            writer.WriteString("content", prompt);
            writer.WriteEndObject();
            writer.WriteEndObject();
        }
        return System.Text.Encoding.UTF8.GetString(ms.ToArray()) + "\n";
    }

    internal static string[] BuildArguments(AgentTurn turn, string? conversationId)
    {
        ArgumentNullException.ThrowIfNull(turn);
        ArgumentException.ThrowIfNullOrWhiteSpace(turn.Prompt);

        var args = new List<string> { "-p", turn.Prompt, "--output-format", "json" };
        AppendFlag(args, "--model", NormalizeModel(turn.Model, turn.Effort));
        AppendFlag(args, "--effort", turn.Effort);
        AppendFlag(args, "--conversation", conversationId);
        return [.. args];
    }

    internal static string? NormalizeModel(string? model, string? effort)
    {
        if (string.IsNullOrWhiteSpace(model)) { return null; }
        var trimmed = model.Trim();
        if (trimmed.Contains("hydrogen", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Model '{trimmed}' is forbidden by IntoChat R4 model policy. Use 'gemini-4-neon-low' instead.");
        }

        var tier = NormalizeEffort(effort);
        return trimmed.ToLowerInvariant() switch
        {
            "neon" or "gemini-neon" => $"gemini-4-neon-{tier}",
            "carbon" or "gemini-carbon" => $"gemini-4-carbon-{(tier == "xhigh" ? "high" : tier)}",
            "helium" or "gemini-helium" => $"gemini-helium-{tier}",
            _ => trimmed,
        };
    }

    internal static string NormalizeEffortValue(string? effort) => NormalizeEffort(effort);

    private static string NormalizeEffort(string? effort)
        => effort?.Trim().ToLowerInvariant() switch
        {
            "low" or "medium" or "high" or "xhigh" => effort.Trim().ToLowerInvariant(),
            _ => "low",
        };

    private static void AppendFlag(List<string> args, string flag, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) { return; }
        args.Add(flag);
        args.Add(value.Trim());
    }
}

internal static class AntigravityJson
{
    public static AgentReply Parse(CliCommandResult raw)
    {
        ArgumentNullException.ThrowIfNull(raw);
        var trimmed = raw.StandardOutput.Trim();
        if (TryExtractStreamResultJson(trimmed, out var streamJson))
        {
            try
            {
                using var streamDoc = JsonDocument.Parse(streamJson);
                if (streamDoc.RootElement.TryGetProperty("result", out var resultObj) && resultObj.ValueKind == JsonValueKind.Object)
                {
                    return ParseObject(resultObj, trimmed, raw);
                }
            }
            catch (JsonException)
            {
            }
        }
        if (TryExtractJsonObject(trimmed, out var json))
        {
            using var doc = JsonDocument.Parse(json);
            return ParseObject(doc.RootElement, trimmed, raw);
        }

        return new AgentReply(trimmed, ConversationId: null, raw.ExitCode, raw.StandardError, raw.ElapsedMs);
    }

    internal static AgentReply ParseResultElement(JsonElement root, string streamedFallback, int elapsedMs)
    {
        var status = ReadString(root, "status");
        var isFailure = !string.IsNullOrWhiteSpace(status)
            && !string.Equals(status, "SUCCESS", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(status, "OK", StringComparison.OrdinalIgnoreCase);
        var text = ReadString(root, "result")
            ?? ReadString(root, "response")
            ?? ReadString(root, "text")
            ?? ReadString(root, "content")
            ?? streamedFallback;
        var err = ReadString(root, "error") ?? (isFailure ? text : string.Empty);
        var conversationId = ReadString(root, "conversation_id")
            ?? ReadString(root, "conversationId")
            ?? ReadString(root, "session_id")
            ?? ReadString(root, "sessionId");
        return new AgentReply(text, conversationId, isFailure ? 1 : 0, err, elapsedMs, ReadUsage(root));
    }

    private static AgentReply ParseObject(JsonElement root, string fallbackText, CliCommandResult raw)
    {
        var text = ReadString(root, "result")
            ?? ReadString(root, "response")
            ?? ReadString(root, "text")
            ?? ReadString(root, "content")
            ?? fallbackText;
        var conversationId = ReadString(root, "conversation_id")
            ?? ReadString(root, "conversationId")
            ?? ReadString(root, "session_id")
            ?? ReadString(root, "sessionId");
        var usage = ReadUsage(root);
        return new AgentReply(text, conversationId, raw.ExitCode, raw.StandardError, raw.ElapsedMs, usage);
    }

    private static bool TryExtractStreamResultJson(string text, out string json)
    {
        json = string.Empty;
        if (string.IsNullOrWhiteSpace(text) || !text.Contains("\"event\":\"result\"", StringComparison.Ordinal)) { return false; }
        foreach (var line in text.Split('\n').Reverse())
        {
            var clean = line.Trim();
            if (clean.StartsWith('{') && clean.Contains("\"event\":\"result\"", StringComparison.Ordinal))
            {
                json = clean;
                return true;
            }
        }
        return false;
    }

    private static AgentUsage? ReadUsage(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("usage", out var usage)
            || usage.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var input = ReadLong(usage, "input_tokens") ?? ReadLong(usage, "prompt_tokens") ?? 0;
        var output = ReadLong(usage, "output_tokens") ?? ReadLong(usage, "completion_tokens") ?? 0;
        var total = ReadLong(usage, "total_tokens") ?? (input + output);
        return input == 0 && output == 0 && total == 0 ? null : new AgentUsage(input, output, total);
    }

    private static long? ReadLong(JsonElement root, string propertyName)
        => root.TryGetProperty(propertyName, out var prop)
            && prop.ValueKind == JsonValueKind.Number
            && prop.TryGetInt64(out var value)
                ? value
                : null;

    private static bool TryExtractJsonObject(string text, out string json)
    {
        json = string.Empty;
        if (string.IsNullOrWhiteSpace(text)) { return false; }

        var start = text.IndexOf('{');
        var end = text.LastIndexOf('}');
        if (start < 0 || end <= start) { return false; }

        var candidate = text[start..(end + 1)];
        try
        {
            using var _ = JsonDocument.Parse(candidate);
            json = candidate;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static string? ReadString(JsonElement root, string propertyName)
        => root.ValueKind == JsonValueKind.Object
            && root.TryGetProperty(propertyName, out var prop)
            && prop.ValueKind == JsonValueKind.String
                ? prop.GetString()
                : null;
}
