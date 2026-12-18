using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Agents;

/// <summary>
/// MEAI <see cref="DelegatingChatClient"/> middleware for local GGUF (llama.cpp) and Ollama models that
/// sometimes emit tool calls as raw <c>&lt;tool_call&gt;...&lt;/tool_call&gt;</c> XML blocks or fenced
/// <c>```json {"name":..., "arguments":...} ```</c> text instead of structured OpenAI <c>tool_calls</c>.
/// Parses those blocks with AOT-safe <see cref="JsonDocument"/> into real <see cref="FunctionCallContent"/>
/// items and strips the raw JSON/XML leakage from assistant text.
/// </summary>
internal sealed partial class ToolCallRecoveryChatClient(IChatClient inner, ILogger? logger = null)
    : DelegatingChatClient(inner)
{
    [GeneratedRegex(@"<tool_call>\s*(?<json>[\s\S]*?)\s*</tool_call>", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex XmlToolCallRegex();

    [GeneratedRegex(@"```(?:json|tool_call)?\s*\r?\n(?<json>[\s\S]*?)\r?\n```", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex FencedJsonRegex();

    [GeneratedRegex(@"```(?:sh|bash|shell|text|txt)?\s*\r?\n(?<body>[\s\S]*?)\r?\n```", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex FencedCallRegex();

    [GeneratedRegex(@"^\s*(?<name>[a-zA-Z_][a-zA-Z0-9_.-]*)\s*\((?<args>[\s\S]*?)\)\s*;?\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex FunctionInvocationRegex();

    [GeneratedRegex(@"(?<key>[a-zA-Z_][a-zA-Z0-9_.-]*)\s*(?:=|:)\s*(?:""(?<dq>(?:\\.|[^""])*)""|'(?<sq>(?:\\.|[^'])*)'|(?<bare>[^,\r\n]+))", RegexOptions.CultureInvariant)]
    private static partial Regex NamedArgRegex();

    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var response = await base.GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);
        if (options?.Tools is not { Count: > 0 })
        {
            return response;
        }

        var allowedToolNames = ExtractAllowedToolNames(options);
        foreach (var message in response.Messages)
        {
            if (message.Role != ChatRole.Assistant)
            {
                continue;
            }

            if (message.Contents.OfType<FunctionCallContent>().Any())
            {
                continue;
            }

            var text = message.Text;
            if (string.IsNullOrWhiteSpace(text))
            {
                continue;
            }

            if (TryRecoverToolCalls(text, out var calls, out var cleanedText, allowedToolNames))
            {
                message.Contents.Clear();
                if (!string.IsNullOrWhiteSpace(cleanedText))
                {
                    message.Contents.Add(new TextContent(cleanedText));
                }

                foreach (var call in calls)
                {
                    message.Contents.Add(call);
                }

                logger?.LogDebug("Recovered {Count} tool call(s) from raw local-model text.", calls.Count);
            }
        }

        return response;
    }

    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        if (options?.Tools is not { Count: > 0 })
        {
            await foreach (var update in base.GetStreamingResponseAsync(messages, options, cancellationToken).ConfigureAwait(false))
            {
                yield return update;
            }
            yield break;
        }

        var bufferedUpdates = new List<ChatResponseUpdate>();
        var textBuffer = new StringBuilder();
        var bufferingForRecovery = false;
        var hasStructuredCall = false;

        await foreach (var update in base.GetStreamingResponseAsync(messages, options, cancellationToken).ConfigureAwait(false))
        {
            if (update.Contents.OfType<FunctionCallContent>().Any())
            {
                hasStructuredCall = true;
            }

            if (!hasStructuredCall && !string.IsNullOrEmpty(update.Text))
            {
                textBuffer.Append(update.Text);
                if (!bufferingForRecovery && LooksLikeToolCallPrefix(textBuffer))
                {
                    bufferingForRecovery = true;
                }
            }

            if (bufferingForRecovery && !hasStructuredCall)
            {
                bufferedUpdates.Add(update);
            }
            else
            {
                if (bufferedUpdates.Count > 0)
                {
                    foreach (var flushed in bufferedUpdates)
                    {
                        yield return flushed;
                    }
                    bufferedUpdates.Clear();
                }

                yield return update;
            }
        }

        if (bufferedUpdates.Count == 0)
        {
            yield break;
        }

        var fullText = textBuffer.ToString();
        var allowedToolNames = ExtractAllowedToolNames(options);
        if (!hasStructuredCall && TryRecoverToolCalls(fullText, out var calls, out var cleanedText, allowedToolNames))
        {
            logger?.LogDebug("Recovered {Count} streamed tool call(s) from raw local-model text.", calls.Count);
            if (!string.IsNullOrWhiteSpace(cleanedText))
            {
                yield return new ChatResponseUpdate(ChatRole.Assistant, cleanedText);
            }

            foreach (var call in calls)
            {
                yield return new ChatResponseUpdate(ChatRole.Assistant, [call]);
            }

            yield break;
        }

        foreach (var flushed in bufferedUpdates)
        {
            yield return flushed;
        }
    }

    internal static bool LooksLikeToolCallPrefix(StringBuilder buffer)
    {
        var text = buffer.ToString();
        return text.Contains("<tool_call", StringComparison.OrdinalIgnoreCase)
            || text.Contains("```", StringComparison.Ordinal)
            || (text.TrimStart().StartsWith('{') && text.Contains("\"name\"", StringComparison.Ordinal));
    }

    internal static bool TryRecoverToolCalls(
        string text,
        out List<FunctionCallContent> calls,
        out string cleanedText,
        IReadOnlySet<string>? allowedToolNames = null)
    {
        var recovered = new List<FunctionCallContent>();
        calls = recovered;
        cleanedText = text;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var working = text;
        var callIndex = 0;

        // 1. <tool_call>...</tool_call> blocks (Qwen2.5 / Hermes XML format)
        working = XmlToolCallRegex().Replace(working, match =>
        {
            var json = match.Groups["json"].Value.Trim();
            var added = TryParseCallsFromJson(json, recovered, ref callIndex, allowedToolNames);
            return added > 0 ? string.Empty : match.Value;
        });

        // 2. Fenced ```json ... ``` blocks containing tool-call JSON
        working = FencedJsonRegex().Replace(working, match =>
        {
            var json = match.Groups["json"].Value.Trim();
            var added = TryParseCallsFromJson(json, recovered, ref callIndex, allowedToolNames);
            return added > 0 ? string.Empty : match.Value;
        });

        // 3. Fenced ```sh / ```text blocks containing registered tool_name(...) calls
        if (allowedToolNames is { Count: > 0 })
        {
            working = FencedCallRegex().Replace(working, match =>
            {
                var body = match.Groups["body"].Value.Trim();
                var added = TryParseFunctionInvocations(body, recovered, ref callIndex, allowedToolNames);
                return added > 0 ? string.Empty : match.Value;
            });
        }

        // 4. Bare JSON object or array at the root if nothing matched yet
        if (recovered.Count == 0)
        {
            var trimmed = working.Trim();
            if ((trimmed.StartsWith('{') && trimmed.EndsWith('}'))
                || (trimmed.StartsWith('[') && trimmed.EndsWith(']')))
            {
                var added = TryParseCallsFromJson(trimmed, recovered, ref callIndex, allowedToolNames);
                if (added > 0)
                {
                    working = string.Empty;
                }
            }
        }

        if (recovered.Count == 0)
        {
            return false;
        }

        cleanedText = working.Trim();
        return true;
    }

    private static HashSet<string>? ExtractAllowedToolNames(ChatOptions? options)
    {
        if (options?.Tools is not { Count: > 0 } tools)
        {
            return null;
        }

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var tool in tools)
        {
            if (!string.IsNullOrWhiteSpace(tool.Name))
            {
                names.Add(tool.Name.Trim());
            }
        }

        return names.Count > 0 ? names : null;
    }

    private static bool IsAllowedTool(string name, IReadOnlySet<string>? allowedToolNames)
        => allowedToolNames is null || allowedToolNames.Contains(name);

    private static int TryParseFunctionInvocations(
        string body,
        List<FunctionCallContent> calls,
        ref int callIndex,
        IReadOnlySet<string> allowedToolNames)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return 0;
        }

        var added = 0;
        var singleMatch = FunctionInvocationRegex().Match(body);
        if (singleMatch.Success)
        {
            if (TryAddFunctionInvocation(singleMatch, calls, ref callIndex, allowedToolNames))
            {
                return 1;
            }
            return 0;
        }

        var lines = body.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var line in lines)
        {
            var match = FunctionInvocationRegex().Match(line);
            if (match.Success && TryAddFunctionInvocation(match, calls, ref callIndex, allowedToolNames))
            {
                added++;
            }
        }

        return added;
    }

    private static bool TryAddFunctionInvocation(
        Match match,
        List<FunctionCallContent> calls,
        ref int callIndex,
        IReadOnlySet<string> allowedToolNames)
    {
        var name = match.Groups["name"].Value.Trim();
        if (string.IsNullOrWhiteSpace(name) || !IsAllowedTool(name, allowedToolNames))
        {
            return false;
        }

        var rawArgs = match.Groups["args"].Value.Trim();
        var args = ParseFunctionInvocationArgs(rawArgs);
        var callId = $"recovered_{++callIndex}_{Guid.NewGuid():N}"[..24];
        calls.Add(new FunctionCallContent(callId, name, args));
        return true;
    }

    private static Dictionary<string, object?> ParseFunctionInvocationArgs(string rawArgs)
    {
        var args = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(rawArgs))
        {
            return args;
        }

        if (rawArgs.StartsWith('{') && rawArgs.EndsWith('}'))
        {
            try
            {
                using var doc = JsonDocument.Parse(rawArgs);
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    foreach (var prop in doc.RootElement.EnumerateObject())
                    {
                        args[prop.Name] = prop.Value.Clone();
                    }
                    return args;
                }
            }
            catch (JsonException)
            {
                // Fall through to named-arg parsing.
            }
        }

        var matches = NamedArgRegex().Matches(rawArgs);
        if (matches.Count > 0)
        {
            foreach (Match m in matches)
            {
                var key = m.Groups["key"].Value.Trim();
                if (m.Groups["dq"].Success)
                {
                    args[key] = Regex.Unescape(m.Groups["dq"].Value);
                }
                else if (m.Groups["sq"].Success)
                {
                    args[key] = m.Groups["sq"].Value.Replace("\\'", "'", StringComparison.Ordinal);
                }
                else
                {
                    var bare = m.Groups["bare"].Value.Trim();
                    args[key] = ParseScalarValue(bare);
                }
            }
            return args;
        }

        args["input"] = rawArgs.Trim('"', '\'');
        return args;
    }

    private static object? ParseScalarValue(string raw)
    {
        if (string.Equals(raw, "true", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        if (string.Equals(raw, "false", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        if (string.Equals(raw, "null", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }
        if (long.TryParse(raw, System.Globalization.CultureInfo.InvariantCulture, out var l))
        {
            return l;
        }
        if (double.TryParse(raw, System.Globalization.CultureInfo.InvariantCulture, out var d))
        {
            return d;
        }
        return raw;
    }

    private static int TryParseCallsFromJson(
        string json,
        List<FunctionCallContent> calls,
        ref int callIndex,
        IReadOnlySet<string>? allowedToolNames)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return 0;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object)
            {
                return TryExtractSingleCall(root, calls, ref callIndex, allowedToolNames) ? 1 : 0;
            }

            if (root.ValueKind == JsonValueKind.Array)
            {
                var added = 0;
                foreach (var item in root.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.Object && TryExtractSingleCall(item, calls, ref callIndex, allowedToolNames))
                    {
                        added++;
                    }
                }
                return added;
            }
        }
        catch (JsonException)
        {
            // Not valid JSON; leave as plain assistant text.
        }

        return 0;
    }

    private static bool TryExtractSingleCall(
        JsonElement obj,
        List<FunctionCallContent> calls,
        ref int callIndex,
        IReadOnlySet<string>? allowedToolNames)
    {
        string? name = null;
        if (obj.TryGetProperty("name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String)
        {
            name = nameEl.GetString();
        }
        else if (obj.TryGetProperty("tool", out var toolEl) && toolEl.ValueKind == JsonValueKind.String)
        {
            name = toolEl.GetString();
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        var trimmedName = name.Trim();
        if (!IsAllowedTool(trimmedName, allowedToolNames))
        {
            return false;
        }

        var args = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (obj.TryGetProperty("arguments", out var argsEl) || obj.TryGetProperty("parameters", out argsEl))
        {
            if (argsEl.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in argsEl.EnumerateObject())
                {
                    args[prop.Name] = prop.Value.Clone();
                }
            }
            else if (argsEl.ValueKind == JsonValueKind.String)
            {
                var rawArgs = argsEl.GetString();
                if (!string.IsNullOrWhiteSpace(rawArgs))
                {
                    try
                    {
                        using var nested = JsonDocument.Parse(rawArgs);
                        if (nested.RootElement.ValueKind == JsonValueKind.Object)
                        {
                            foreach (var prop in nested.RootElement.EnumerateObject())
                            {
                                args[prop.Name] = prop.Value.Clone();
                            }
                        }
                    }
                    catch (JsonException)
                    {
                        args["input"] = rawArgs;
                    }
                }
            }
        }

        var callId = $"recovered_{++callIndex}_{Guid.NewGuid():N}"[..24];
        calls.Add(new FunctionCallContent(callId, name.Trim(), args));
        return true;
    }
}
