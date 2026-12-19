using System.Text;
using Microsoft.Extensions.AI;

namespace IntoChat.OS.Modules.AI.Models.GeminiCli;

internal static class GeminiCliPromptBuilder
{
    internal static string BuildPrompt(IEnumerable<ChatMessage> messages, ChatOptions? options)
    {
        var list = messages as IReadOnlyList<ChatMessage> ?? [.. messages];
        var (systemParts, conversation) = PartitionMessages(list, options);

        if (systemParts.Count == 0 && conversation.Count == 1 && conversation[0].Role == ChatRole.User)
        {
            return conversation[0].Text;
        }

        return FormatConversation(systemParts, conversation);
    }

    internal static IReadOnlyList<string> BuildArguments(string prompt, string? modelId, bool stream)
    {
        var args = new List<string>
        {
            "--skip-trust",
            "-p",
            prompt,
            "-o",
            stream ? "stream-json" : "json",
        };

        var normalizedModel = NormalizeModelId(modelId);
        if (!string.IsNullOrWhiteSpace(normalizedModel))
        {
            args.Add("-m");
            args.Add(normalizedModel);
        }

        return args;
    }

    internal static string? NormalizeModelId(string? modelId)
    {
        if (string.IsNullOrWhiteSpace(modelId))
        {
            return null;
        }

        var trimmed = modelId.Trim();
        if (trimmed.StartsWith(GeminiCliChatClient.ProviderPrefix, StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed[GeminiCliChatClient.ProviderPrefix.Length..];
        }

        return string.IsNullOrWhiteSpace(trimmed)
            || string.Equals(trimmed, "auto", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "gemini-cli", StringComparison.OrdinalIgnoreCase)
            ? null
            : trimmed;
    }

    private static (List<string> SystemParts, List<(ChatRole Role, string Text)> Conversation) PartitionMessages(
        IReadOnlyList<ChatMessage> messages,
        ChatOptions? options)
    {
        var systemParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(options?.Instructions)) { systemParts.Add(options.Instructions.Trim()); }

        var conversation = new List<(ChatRole Role, string Text)>();
        foreach (var message in messages)
        {
            if (string.IsNullOrWhiteSpace(message.Text)) { continue; }

            var trimmed = message.Text.Trim();
            if (message.Role == ChatRole.System) { systemParts.Add(trimmed); }
            else { conversation.Add((message.Role, trimmed)); }
        }

        return (systemParts, conversation);
    }

    private static string FormatConversation(List<string> systemParts, List<(ChatRole Role, string Text)> conversation)
    {
        var sb = new StringBuilder();
        if (systemParts.Count > 0)
        {
            _ = sb.AppendLine("System instructions:");
            _ = sb.AppendLine(string.Join("\n\n", systemParts));
            if (conversation.Count > 0)
            {
                _ = sb.AppendLine();
            }
        }

        foreach (var (role, text) in conversation)
        {
            var label = role == ChatRole.User ? "User"
                : role == ChatRole.Assistant ? "Assistant"
                : role == ChatRole.Tool ? "Tool"
                : role.Value;
            _ = sb.Append(label).Append(": ").AppendLine(text);
        }

        return sb.ToString().Trim();
    }
}
