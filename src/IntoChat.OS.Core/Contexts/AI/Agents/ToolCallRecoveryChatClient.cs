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

            if (TryRecoverToolCalls(text, out var calls, out var cleanedText))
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
        if (!hasStructuredCall && TryRecoverToolCalls(fullText, out var calls, out var cleanedText))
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
        out string cleanedText)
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
            var added = TryParseCallsFromJson(json, recovered, ref callIndex);
            return added > 0 ? string.Empty : match.Value;
        });

        // 2. Fenced ```json ... ``` blocks containing tool-call JSON
        working = FencedJsonRegex().Replace(working, match =>
        {
            var json = match.Groups["json"].Value.Trim();
            var added = TryParseCallsFromJson(json, recovered, ref callIndex);
            return added > 0 ? string.Empty : match.Value;
        });

        // 3. Bare JSON object or array at the root if nothing matched yet
        if (recovered.Count == 0)
        {
            var trimmed = working.Trim();
            if ((trimmed.StartsWith('{') && trimmed.EndsWith('}'))
                || (trimmed.StartsWith('[') && trimmed.EndsWith(']')))
            {
                var added = TryParseCallsFromJson(trimmed, recovered, ref callIndex);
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

    private static int TryParseCallsFromJson(string json, List<FunctionCallContent> calls, ref int callIndex)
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
                return TryExtractSingleCall(root, calls, ref callIndex) ? 1 : 0;
            }

            if (root.ValueKind == JsonValueKind.Array)
            {
                var added = 0;
                foreach (var item in root.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.Object && TryExtractSingleCall(item, calls, ref callIndex))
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

    private static bool TryExtractSingleCall(JsonElement obj, List<FunctionCallContent> calls, ref int callIndex)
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
