using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.AI;

namespace IntoChat.OS.SkillVerifier;

internal sealed partial class DeterministicScenarioChatClient : IChatClient
{
    public static DeterministicScenarioChatClient Instance { get; } = new();

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var prompt = LastUserPrompt(messages.ToList());
        var schema = options?.ResponseFormat is ChatResponseFormatJson { Schema: { ValueKind: not JsonValueKind.Undefined and not JsonValueKind.Null } el }
            ? el.GetRawText()
            : null;
        var text = ResolveReplyText(prompt, schema);
        return Task.FromResult(CreateResponse(options, text));
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var response = await GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);
        var full = response.Text;
        var modelId = options?.ModelId ?? "echo";
        if (full.StartsWith("Echo: ", StringComparison.Ordinal) && full.Length > 6)
        {
            yield return new ChatResponseUpdate(ChatRole.Assistant, "Echo: ") { ModelId = modelId, ResponseId = "resp-1" };
            await Task.Yield();
            yield return new ChatResponseUpdate(ChatRole.Assistant, full[6..]) { ModelId = modelId, ResponseId = "resp-1", FinishReason = ChatFinishReason.Stop };
            yield break;
        }

        yield return new ChatResponseUpdate(ChatRole.Assistant, full) { ModelId = modelId, ResponseId = "resp-1", FinishReason = ChatFinishReason.Stop };
    }

    public object? GetService(Type serviceType, object? serviceKey = null)
        => serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;

    public void Dispose()
    {
    }

    private static ChatResponse CreateResponse(ChatOptions? options, string text)
        => new(new ChatMessage(ChatRole.Assistant, text))
        {
            ModelId = options?.ModelId ?? "echo",
            ResponseId = "resp-1",
            FinishReason = ChatFinishReason.Stop,
            Usage = new UsageDetails { InputTokenCount = 1, OutputTokenCount = 1, TotalTokenCount = 2 },
        };

    private static string ResolveReplyText(string prompt, string? schema)
    {
        if (prompt.Contains("Questions:", StringComparison.Ordinal) && prompt.Contains("- route:", StringComparison.Ordinal))
        {
            var routeChoice = ScenarioModelPatterns.StandingRuleRegex().IsMatch(prompt) ? "StandingOwnerRule" : "DirectInoTurn";
            return $"{{\"route\":{{\"choice\":\"{routeChoice}\",\"confidence\":0.95}}}}";
        }

        return schema is not null ? ClassifyScenarioJson(prompt, schema) : $"Echo: {prompt}";
    }

    private static string ClassifyScenarioJson(string prompt, string schema)
    {
        if (schema.Contains("fact", StringComparison.OrdinalIgnoreCase))
        {
            var idx = prompt.IndexOf("Fact:", StringComparison.OrdinalIgnoreCase);
            if (idx < 0)
            {
                return """{"subject":"","fact":""}""";
            }

            var rawFact = prompt[(idx + "Fact:".Length)..].Trim().Split('\n')[0].Trim().Trim('"');
            return $"{{\"subject\":\"conversation\",\"fact\":\"{JsonEncodedText.Encode(rawFact)}\"}}";
        }

        var expMatch = ScenarioModelPatterns.ExperienceCommandRegex().Match(prompt);
        if (expMatch.Success)
        {
            return $"{{\"intent\":\"experience\",\"experienceId\":\"{JsonEncodedText.Encode(expMatch.Groups["id"].Value)}\"}}";
        }

        var ruleMatch = ScenarioModelPatterns.StandingRuleRegex().Match(prompt);
        return ruleMatch.Success
            ? $"{{\"intent\":\"rule\",\"ruleText\":\"{JsonEncodedText.Encode(ruleMatch.Groups["rule"].Value.Trim().Trim('"', '\''))}\"}}"
            : """{"intent":"reply"}""";
    }

    private static string LastUserPrompt(IReadOnlyList<ChatMessage> messages)
    {
        for (var i = messages.Count - 1; i >= 0; i--)
        {
            if (messages[i].Role == ChatRole.User && !string.IsNullOrEmpty(messages[i].Text))
            {
                return messages[i].Text!;
            }
        }

        return string.Empty;
    }

    private static partial class ScenarioModelPatterns
    {
        [GeneratedRegex(@"(?:^|[\s""'])/experience\s+(?<id>\S+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
        public static partial Regex ExperienceCommandRegex();

        [GeneratedRegex(@"(?:Remember rule:|Preference:)\s*(?<rule>[^\r\n""]+)|(?<rule>(?:Always|Never)\s+[^\r\n""]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
        public static partial Regex StandingRuleRegex();
    }
}
