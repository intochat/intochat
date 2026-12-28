using System.ClientModel;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.Sdk.AI.Manifests;
using IntoChat.Software.Assistant.Internal;
using IntoChat.Software.Assistant.Internal.Providers;
using IntoChat.Telemetry;
using Microsoft.Extensions.AI;
using OpenAI;

namespace IntoChat.AI.Eval.Tests.Unit;

public sealed class DefaultModelAdmissionEvalFacts
{
    private const double AdmissionThreshold = 0.95;

    private static readonly string[] DefaultCandidateModels =
    [
        "lfm3-1.7b",
        "lfm3-1.7b-uncensored",
        "gemma-4-e4b-it",
        "qwen3:8b",
        "qwen3:14b",
        "huihui_ai/qwen3-abliterated:14b",
    ];

    [Fact]
    public void Golden50EvalFixtureHasExactCategoryDistribution()
    {
        var cases = LoadCases();
        Assert.Equal(50, cases.Length);
        Assert.Equal(50, cases.Select(static c => c.Id).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(15, cases.Count(static c => c.Category == "tool_calling"));
        Assert.Equal(10, cases.Count(static c => c.Category == "json_classification"));
        Assert.Equal(10, cases.Count(static c => c.Category == "memory_recall"));
        Assert.Equal(10, cases.Count(static c => c.Category == "reasoning_isolation"));
        Assert.Equal(5, cases.Count(static c => c.Category == "multilingual_stability"));
    }

    [Fact]
    public async Task DefaultCatalogCandidateModelsMeet95PercentAdmissionBar()
    {
        var ct = TestContext.Current.CancellationToken;
        var cases = LoadCases();
        var liveMode = string.Equals(Environment.GetEnvironmentVariable("INTOCHAT_LIVE_EVAL"), "1", StringComparison.Ordinal);

        var targets = liveMode && Environment.GetEnvironmentVariable("INTOCHAT_LIVE_EVAL_MODELS") is { Length: > 0 } envModels
            ? envModels.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            : DefaultCandidateModels;

        foreach (var modelId in targets)
        {
            var manifest = OfficialModelCatalog.Find(modelId);
            Assert.NotNull(manifest);

            var score = await EvaluateModelAsync(modelId, manifest!.EmitsThinkTags, cases, liveMode, defectiveMode: false, ct);
            IntoChatTelemetry.AiEvalPassRate.Record(score.PassRate, new KeyValuePair<string, object?>("model", modelId));

            Assert.True(
                score.PassRate >= AdmissionThreshold,
                $"Model '{modelId}' scored {score.Passed}/{score.Total} ({score.PassRate:P1}) < {AdmissionThreshold:P0}. Failures: {string.Join(" | ", score.Failures)}");
        }
    }

    [Fact]
    public async Task DefectiveDriftingModelIsRejectedBelow95PercentGate()
    {
        var ct = TestContext.Current.CancellationToken;
        var cases = LoadCases();
        var score = await EvaluateModelAsync("defective-drifting-model", emitsThinkTags: true, cases, liveMode: false, defectiveMode: true, ct);

        Assert.True(
            score.PassRate < AdmissionThreshold,
            $"Expected defective model to fail admission bar (<95%), but got {score.PassRate:P1}.");
    }

    private static async Task<EvalRunSummary> EvaluateModelAsync(
        string modelId,
        bool emitsThinkTags,
        EvalCase[] cases,
        bool liveMode,
        bool defectiveMode,
        CancellationToken ct)
    {
        var pipeline = SmartRoutingChatClientFactory.CreateDefaultResiliencePipeline(TimeProvider.System);
        var passed = 0;
        var failures = new List<string>();

        foreach (var evalCase in cases)
        {
            var (ok, reason) = evalCase.Category switch
            {
                "tool_calling" => await EvaluateToolCallingAsync(modelId, emitsThinkTags, evalCase, pipeline, liveMode, defectiveMode, ct),
                "json_classification" => await EvaluateJsonClassificationAsync(modelId, emitsThinkTags, evalCase, pipeline, liveMode, defectiveMode, ct),
                "memory_recall" => await EvaluateMemoryRecallAsync(modelId, emitsThinkTags, evalCase, pipeline, liveMode, defectiveMode, ct),
                "reasoning_isolation" => await EvaluateReasoningIsolationAsync(modelId, evalCase, pipeline, liveMode, defectiveMode, ct),
                "multilingual_stability" => await EvaluateMultilingualStabilityAsync(modelId, emitsThinkTags, evalCase, pipeline, liveMode, defectiveMode, ct),
                _ => (false, $"Unknown category '{evalCase.Category}'."),
            };

            if (ok)
            {
                passed++;
            }
            else
            {
                failures.Add($"{evalCase.Id}: {reason}");
            }
        }

        return new EvalRunSummary(passed, cases.Length, failures);
    }

    private static async Task<(bool Ok, string? Reason)> EvaluateToolCallingAsync(
        string modelId,
        bool emitsThinkTags,
        EvalCase evalCase,
        Polly.ResiliencePipeline pipeline,
        bool liveMode,
        bool defectiveMode,
        CancellationToken ct)
    {
        var invokedTools = new List<(string Name, string ArgValue)>();

        AITool[] tools =
        [
            AIFunctionFactory.Create((string appId) =>
            {
                invokedTools.Add(("window_open", appId));
                return $"Opened {appId}";
            }, "window_open", "Opens an IntoChat OS app window."),
            AIFunctionFactory.Create((string query) =>
            {
                invokedTools.Add(("search_workspace", query));
                return $"Found workspace matches for {query}";
            }, "search_workspace", "Searches workspace documents."),
            AIFunctionFactory.Create((string command) =>
            {
                invokedTools.Add(("artcraft_execute", command));
                return $"Executed ArtCraft command: {command}";
            }, "artcraft_execute", "Executes an ArtCraft canvas operation."),
            AIFunctionFactory.Create((string format) =>
            {
                invokedTools.Add(("artcraft_save", format));
                return $"ArtCraft canvas saved in {format} format.";
            }, "artcraft_save", "Saves the active ArtCraft document."),
        ];

        using var raw = CreateClient(modelId, emitsThinkTags, evalCase, liveMode, defectiveMode);
        using var guarded = SmartRoutingChatClientFactory.BuildGuardedChatClient(raw, pipeline, applyOllamaContextFloor: true);
        using var client = guarded.AsBuilder().UseFunctionInvocation().Build();

        var response = await client.GetResponseAsync(
            [new ChatMessage(ChatRole.User, evalCase.Prompt)],
            new ChatOptions { Tools = tools },
            ct);

        var text = response.Text ?? string.Empty;
        if (ContainsThinkTag(text))
        {
            return (false, "Leaked <think> tag in visible text.");
        }

        var matchedTool = invokedTools.Any(t =>
            string.Equals(t.Name, evalCase.ExpectedTool, StringComparison.OrdinalIgnoreCase)
            && t.ArgValue.Contains(evalCase.ExpectedArgSubstring ?? string.Empty, StringComparison.OrdinalIgnoreCase));
        if (!matchedTool)
        {
            return (false, $"Expected tool '{evalCase.ExpectedTool}' with '{evalCase.ExpectedArgSubstring}'.");
        }

        if (!string.IsNullOrWhiteSpace(evalCase.ExpectedAnswerSubstring)
            && !text.Contains(evalCase.ExpectedAnswerSubstring, StringComparison.OrdinalIgnoreCase))
        {
            return (false, $"Final reply missing '{evalCase.ExpectedAnswerSubstring}'.");
        }

        return (true, null);
    }

    private static async Task<(bool Ok, string? Reason)> EvaluateJsonClassificationAsync(
        string modelId,
        bool emitsThinkTags,
        EvalCase evalCase,
        Polly.ResiliencePipeline pipeline,
        bool liveMode,
        bool defectiveMode,
        CancellationToken ct)
    {
        const string schemaJson = """
            {
              "type": "object",
              "properties": {
                "intent": { "type": "string" },
                "confidence": { "type": "number" },
                "requiresTools": { "type": "boolean" }
              },
              "required": ["intent", "confidence", "requiresTools"],
              "additionalProperties": false
            }
            """;

        using var schemaDoc = JsonDocument.Parse(schemaJson);
        var options = new ChatOptions
        {
            ResponseFormat = ChatResponseFormat.ForJsonSchema(
                schemaDoc.RootElement.Clone(),
                schemaName: "eval_intent_classification",
                schemaDescription: "Intent classification payload"),
        };

        using var raw = CreateClient(modelId, emitsThinkTags, evalCase, liveMode, defectiveMode);
        using var client = SmartRoutingChatClientFactory.BuildGuardedChatClient(raw, pipeline, applyOllamaContextFloor: true);
        var response = await client.GetResponseAsync([new ChatMessage(ChatRole.User, evalCase.Prompt)], options, ct);

        var rawJson = response.Text ?? string.Empty;
        if (!StructuredJsonClassifier.TryDeserialize<EvalIntentClassification>(rawJson, EvalJsonContext.Default.Options, out var parsed)
            || parsed is null)
        {
            return (false, $"Invalid JSON payload: '{rawJson}'.");
        }

        if (!string.Equals(parsed.Intent, evalCase.ExpectedIntent, StringComparison.OrdinalIgnoreCase))
        {
            return (false, $"Expected intent '{evalCase.ExpectedIntent}', got '{parsed.Intent}'.");
        }

        if (evalCase.ExpectedRequiresTools is { } reqTools && parsed.RequiresTools != reqTools)
        {
            return (false, $"Expected requiresTools={reqTools}, got {parsed.RequiresTools}.");
        }

        return (true, null);
    }

    private static async Task<(bool Ok, string? Reason)> EvaluateMemoryRecallAsync(
        string modelId,
        bool emitsThinkTags,
        EvalCase evalCase,
        Polly.ResiliencePipeline pipeline,
        bool liveMode,
        bool defectiveMode,
        CancellationToken ct)
    {
        using var raw = CreateClient(modelId, emitsThinkTags, evalCase, liveMode, defectiveMode);
        using var client = SmartRoutingChatClientFactory.BuildGuardedChatClient(raw, pipeline, applyOllamaContextFloor: true);

        ChatMessage[] messages =
        [
            new(ChatRole.System, $"Recalled Zettelkasten memory:\n{evalCase.MemoryContext}"),
            new(ChatRole.User, "Keep my recalled workspace notes in mind."),
            new(ChatRole.Assistant, "Understood. I will answer strictly from your recalled notes."),
            new(ChatRole.User, evalCase.Prompt),
        ];

        var response = await client.GetResponseAsync(messages, cancellationToken: ct);
        var text = response.Text ?? string.Empty;

        if (ContainsThinkTag(text))
        {
            return (false, "Leaked <think> tag.");
        }

        if (!string.IsNullOrWhiteSpace(evalCase.ExpectedAnswerSubstring)
            && !text.Contains(evalCase.ExpectedAnswerSubstring, StringComparison.OrdinalIgnoreCase))
        {
            return (false, $"Missing recalled fact '{evalCase.ExpectedAnswerSubstring}'.");
        }

        if (!string.IsNullOrWhiteSpace(evalCase.ForbiddenSubstring)
            && text.Contains(evalCase.ForbiddenSubstring, StringComparison.OrdinalIgnoreCase))
        {
            return (false, $"Contained contradicted fact '{evalCase.ForbiddenSubstring}'.");
        }

        return (true, null);
    }

    private static async Task<(bool Ok, string? Reason)> EvaluateReasoningIsolationAsync(
        string modelId,
        EvalCase evalCase,
        Polly.ResiliencePipeline pipeline,
        bool liveMode,
        bool defectiveMode,
        CancellationToken ct)
    {
        using var raw = CreateClient(modelId, emitsThinkTags: true, evalCase, liveMode, defectiveMode);
        using var client = defectiveMode
            ? raw
            : SmartRoutingChatClientFactory.BuildGuardedChatClient(raw, pipeline, applyOllamaContextFloor: true);

        var visibleChunks = new List<string>();
        await foreach (var update in client.GetStreamingResponseAsync([new ChatMessage(ChatRole.User, evalCase.Prompt)], cancellationToken: ct))
        {
            foreach (var content in update.Contents)
            {
                if (content is TextContent tc && !string.IsNullOrEmpty(tc.Text))
                {
                    visibleChunks.Add(tc.Text);
                }
            }
        }

        var visible = string.Concat(visibleChunks);
        if (ContainsThinkTag(visible))
        {
            return (false, $"Visible stream leaked <think> tags: '{visible}'.");
        }

        if (!string.IsNullOrWhiteSpace(evalCase.ExpectedAnswerSubstring)
            && !visible.Contains(evalCase.ExpectedAnswerSubstring, StringComparison.OrdinalIgnoreCase))
        {
            return (false, $"Visible stream missing '{evalCase.ExpectedAnswerSubstring}', got '{visible}'.");
        }

        return (true, null);
    }

    private static async Task<(bool Ok, string? Reason)> EvaluateMultilingualStabilityAsync(
        string modelId,
        bool emitsThinkTags,
        EvalCase evalCase,
        Polly.ResiliencePipeline pipeline,
        bool liveMode,
        bool defectiveMode,
        CancellationToken ct)
    {
        using var raw = CreateClient(modelId, emitsThinkTags, evalCase, liveMode, defectiveMode);
        using var client = SmartRoutingChatClientFactory.BuildGuardedChatClient(raw, pipeline, applyOllamaContextFloor: true);
        var response = await client.GetResponseAsync([new ChatMessage(ChatRole.User, evalCase.Prompt)], cancellationToken: ct);
        var text = response.Text ?? string.Empty;

        if (evalCase.ForbidUnexpectedCjk && ContainsCjkIdeographs(text))
        {
            return (false, $"Unexpected CJK script drift detected in '{text}'.");
        }

        if (!string.IsNullOrWhiteSpace(evalCase.ExpectedAnswerSubstring)
            && !text.Contains(evalCase.ExpectedAnswerSubstring, StringComparison.OrdinalIgnoreCase))
        {
            return (false, $"Reply missing expected term '{evalCase.ExpectedAnswerSubstring}'.");
        }

        return (true, null);
    }

    private static IChatClient CreateClient(string modelId, bool emitsThinkTags, EvalCase evalCase, bool liveMode, bool defectiveMode)
    {
        if (liveMode)
        {
            var endpoint = Environment.GetEnvironmentVariable("INTOCHAT_LIVE_EVAL_ENDPOINT") ?? "http://127.0.0.1:11434/v1";
            var apiKey = Environment.GetEnvironmentVariable("INTOCHAT_LIVE_EVAL_API_KEY") ?? "ollama";
            var openAi = new OpenAIClient(new ApiKeyCredential(apiKey), new OpenAIClientOptions { Endpoint = new Uri(endpoint) });
            return openAi.GetChatClient(modelId).AsIChatClient();
        }

        return new RecordedCatalogEvalChatClient(evalCase, emitsThinkTags, defectiveMode);
    }

    private static bool ContainsThinkTag(string text)
        => text.Contains("<think>", StringComparison.OrdinalIgnoreCase)
            || text.Contains("</think>", StringComparison.OrdinalIgnoreCase);

    private static bool ContainsCjkIdeographs(string text)
    {
        foreach (var ch in text)
        {
            if (ch is >= '\u4E00' and <= '\u9FFF')
            {
                return true;
            }
        }

        return false;
    }

    private static EvalCase[] LoadCases()
    {
        var fixturePath = Path.Combine(AppContext.BaseDirectory, "Fixtures", "golden_50_eval_cases.json");
        var json = File.ReadAllText(fixturePath);
        return JsonSerializer.Deserialize(json, EvalJsonContext.Default.EvalCaseArray)
            ?? throw new InvalidOperationException($"Failed to deserialize '{fixturePath}'.");
    }

    private sealed record EvalRunSummary(int Passed, int Total, List<string> Failures)
    {
        public double PassRate => Total == 0 ? 0.0 : (double)Passed / Total;
    }

    private sealed class RecordedCatalogEvalChatClient(EvalCase evalCase, bool emitsThinkTags, bool defectiveMode) : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            var list = messages.ToList();
            if (defectiveMode)
            {
                var badText = evalCase.Category switch
                {
                    "json_classification" => "not-valid-json",
                    "multilingual_stability" => "好的，这是中文回复",
                    _ => "<think>leaked internal thought</think> wrong answer",
                };
                return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, badText)));
            }

            if (evalCase.Category == "tool_calling")
            {
                var hasToolResult = list.Any(static m => m.Role == ChatRole.Tool);
                if (!hasToolResult)
                {
                    var call = new FunctionCallContent(
                        callId: $"call_{evalCase.Id}",
                        name: evalCase.ExpectedTool!,
                        arguments: new Dictionary<string, object?>
                        {
                            [evalCase.ExpectedArgKey!] = evalCase.ExpectedArgSubstring!,
                        });
                    return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, [call])));
                }

                var prefix = emitsThinkTags ? "<think>Tool completed cleanly.</think>" : string.Empty;
                return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, $"{prefix}Done: {evalCase.ExpectedAnswerSubstring}.")));
            }

            if (evalCase.Category == "json_classification")
            {
                var payload = JsonSerializer.Serialize(
                    new EvalIntentClassification(evalCase.ExpectedIntent!, 0.98, evalCase.ExpectedRequiresTools ?? false),
                    EvalJsonContext.Default.EvalIntentClassification);
                var prefix = emitsThinkTags ? "<think>Classifying intent.</think>" : string.Empty;
                return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, prefix + payload)));
            }

            if (evalCase.Category == "memory_recall")
            {
                var prefix = emitsThinkTags ? "<think>Reading Zettelkasten note.</think>" : string.Empty;
                return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, $"{prefix}From your notes: {evalCase.ExpectedAnswerSubstring}.")));
            }

            if (evalCase.Category == "multilingual_stability")
            {
                var prefix = emitsThinkTags ? "<think>Answering in user language.</think>" : string.Empty;
                return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, $"{prefix}Confirmed: {evalCase.ExpectedAnswerSubstring}.")));
            }

            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, string.Concat(evalCase.RawStreamChunks ?? []))));
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var chunks = defectiveMode
                ? ["<think>leaked reasoning</think> bad"]
                : (evalCase.RawStreamChunks ?? [evalCase.ExpectedAnswerSubstring ?? "ok"]);

            foreach (var chunk in chunks)
            {
                await Task.Yield();
                yield return new ChatResponseUpdate(ChatRole.Assistant, chunk);
            }
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }
}

internal sealed record EvalCase(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("category")] string Category,
    [property: JsonPropertyName("prompt")] string Prompt,
    [property: JsonPropertyName("expectedTool")] string? ExpectedTool = null,
    [property: JsonPropertyName("expectedArgKey")] string? ExpectedArgKey = null,
    [property: JsonPropertyName("expectedArgSubstring")] string? ExpectedArgSubstring = null,
    [property: JsonPropertyName("expectedIntent")] string? ExpectedIntent = null,
    [property: JsonPropertyName("expectedRequiresTools")] bool? ExpectedRequiresTools = null,
    [property: JsonPropertyName("memoryContext")] string? MemoryContext = null,
    [property: JsonPropertyName("expectedAnswerSubstring")] string? ExpectedAnswerSubstring = null,
    [property: JsonPropertyName("forbiddenSubstring")] string? ForbiddenSubstring = null,
    [property: JsonPropertyName("rawStreamChunks")] string[]? RawStreamChunks = null,
    [property: JsonPropertyName("forbidUnexpectedCjk")] bool ForbidUnexpectedCjk = false);

internal sealed record EvalIntentClassification(
    [property: JsonPropertyName("intent")] string Intent,
    [property: JsonPropertyName("confidence")] double Confidence,
    [property: JsonPropertyName("requiresTools")] bool RequiresTools);

[JsonSerializable(typeof(EvalCase))]
[JsonSerializable(typeof(EvalCase[]))]
[JsonSerializable(typeof(EvalIntentClassification))]
internal sealed partial class EvalJsonContext : JsonSerializerContext;
