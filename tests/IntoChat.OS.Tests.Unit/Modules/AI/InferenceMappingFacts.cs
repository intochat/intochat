using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Models.Ollama;
using Microsoft.Extensions.AI;

namespace IntoChat.OS.Modules.AI.Tests.Unit;

public sealed class InferenceMappingFacts
{
    private static ModelDescriptor Model(CapabilitySupport tools = CapabilitySupport.Unsupported, CapabilitySupport vision = CapabilitySupport.Unsupported,
        CapabilitySupport temperature = CapabilitySupport.Unsupported, long? maximumOutput = null, string[]? reasoning = null)
        => new("test", "model", null, "1", tools, vision, CapabilitySupport.Unsupported,
            MaximumOutputTokens: maximumOutput, Temperature: temperature, AllowedReasoning: reasoning);

    private static InferenceRequest Request(AiContent content, InferenceOptions? options = null, IReadOnlyList<InferenceTool>? tools = null)
        => new([new AiMessage("user", [content])], Options: options, Tools: tools);

    [Fact]
    public void MessagesMediaAndToolCallsRoundTripAndValidateModalitiesAndBudgets()
    {
        var back = InferenceMapping.FromChatMessage(InferenceMapping.ToChatMessage(new AiMessage("assistant", [new AiText("hi"), new AiReasoning("because")])));
        Assert.Equal("assistant", back.Role);
        Assert.Equal<AiContent>([new AiText("hi"), new AiReasoning("because")], back.Content);

        var toolBack = InferenceMapping.FromChatMessage(InferenceMapping.ToChatMessage(
            new AiMessage("assistant", [new AiToolCall("c1", "search", "{\"q\":\"x\"}"), new AiToolResult("c1", "{\"ok\":true}")])));
        var call = Assert.IsType<AiToolCall>(toolBack.Content[0]);
        Assert.Equal(("c1", "search"), (call.CallId, call.Name));
        Assert.Contains("\"q\"", call.ArgumentsJson, StringComparison.Ordinal);
        Assert.Contains("true", Assert.IsType<AiToolResult>(toolBack.Content[1]).ResultJson, StringComparison.OrdinalIgnoreCase);

        var rawTextBack = InferenceMapping.FromChatMessage(InferenceMapping.ToChatMessage(new AiMessage("tool", [new AiToolResult("c2", "code/Program.cs\ncode/App.cs")])));
        Assert.Contains("code/Program.cs", Assert.IsType<AiToolResult>(rawTextBack.Content[0]).ResultJson, StringComparison.Ordinal);

        Assert.Throws<ArgumentException>(() => InferenceMapping.ToChatMessage(new AiMessage("narrator", [new AiText("x")])));
        Assert.Throws<ArgumentNullException>(() => InferenceMapping.ToChatMessage(null!));
        Assert.ThrowsAny<Exception>(() => InferenceMapping.ToContent(new AiToolCall("c", "t", "null")));

        (string Uri, string? Media, bool Accepted)[] remoteCases =
        [
            ("https://example.test/a.png", "image/png", true),
            ("http://example.test/a.png", "image/png", true),
            ("ftp://example.test/a.png", "image/png", false),
            ("https://example.test/a.png", "audio/wav", false),
            ("https://example.test/a.png", null, false),
            ("not a uri", "image/png", false),
        ];
        foreach (var (uri, mediaType, accepted) in remoteCases)
        {
            if (accepted) { Assert.IsType<UriContent>(InferenceMapping.ToContent(new AiImage(uri, mediaType))); }
            else { Assert.Throws<ArgumentException>(() => InferenceMapping.ToContent(new AiImage(uri, mediaType))); }
        }

        var png = "data:image/png;base64," + Convert.ToBase64String([1, 2, 3]);
        Assert.IsType<DataContent>(InferenceMapping.ToContent(new AiImage(png)));
        Assert.Throws<ArgumentException>(() => InferenceMapping.ToContent(new AiAudio(png)));
        Assert.Throws<ArgumentException>(() => InferenceMapping.ToContent(new AiImage("data:image/png;base64,")));
        Assert.Throws<ArgumentException>(() => InferenceMapping.ToContent(new AiImage("data:image/png;base64," + new string('A', 12 * 1024 * 1024))));
    }

    [Fact]
    public void RequestValidationOverrideMergingAndOllamaContextLimitsHold()
    {
        Assert.Throws<ArgumentException>(() => InferenceMapping.ValidateRequest(new InferenceRequest([]), Model()));
        Assert.Throws<ArgumentException>(() => InferenceMapping.ValidateRequest(Request(new AiImage("https://example.test/a.png", "image/png")), Model()));
        Assert.Throws<ArgumentException>(() => InferenceMapping.ValidateRequest(Request(new AiAudio("https://example.test/a.wav", "audio/wav")), Model(vision: CapabilitySupport.Supported)));
        Assert.Throws<ArgumentException>(() => InferenceMapping.ValidateRequest(Request(new AiText("x"), tools: [new InferenceTool("t", "d", "{}")]), Model()));
        InferenceMapping.ValidateRequest(Request(new AiImage("https://example.test/a.png", "image/png")), Model(vision: CapabilitySupport.Supported));
        InferenceMapping.ValidateRequest(Request(new AiText("x"), tools: [new InferenceTool("t", "d", "{}")]), Model(tools: CapabilitySupport.Supported));

        Assert.Throws<ArgumentException>(() => InferenceMapping.ValidateRequest(Request(new AiText("x"), new InferenceOptions(Temperature: 0.5f)), Model()));
        Assert.Throws<ArgumentException>(() => InferenceMapping.ValidateRequest(Request(new AiText("x"), new InferenceOptions(Reasoning: "high")), Model()));
        Assert.Throws<ArgumentException>(() => InferenceMapping.ValidateRequest(Request(new AiText("x"), new InferenceOptions(MaxOutputTokens: 100)), Model(maximumOutput: 50)));
        InferenceMapping.ValidateRequest(Request(new AiText("x"), new InferenceOptions(Temperature: 0.5f, Reasoning: "HIGH", MaxOutputTokens: 50)),
            Model(temperature: CapabilitySupport.Supported, maximumOutput: 50, reasoning: ["high"]));

        var (selection, settings) = InferenceMapping.Merge(new ModelSelection("base"), new InferenceOptions(Temperature: 0.1f),
            new InferenceOverride("a", 0.2f, 0.5f, "low", 100, null), null, new InferenceOverride(null, 0.9f, null, null, 300, "pirate"));
        Assert.Equal(new ModelSelection("a", "low", 300), selection);
        Assert.Equal(new InferenceOptions(Temperature: 0.9f, TopP: 0.5f, MaxOutputTokens: 300), settings);

        Assert.Null(InferenceOverride.Parse("{not json"));
        Assert.Equal(new InferenceOverride("m", 0.3f, null, null, null, null), InferenceOverride.Parse("{\"MODEL\":\"m\",\"temperature\":0.3}"));
        Assert.Equal((new ModelSelection(null, "high", 50), new InferenceOptions(MaxOutputTokens: 50)), InferenceMapping.Merge(null, new InferenceOptions(Reasoning: "high", MaxOutputTokens: 50)));
        Assert.Equal((null, null), InferenceMapping.Merge(null, null));

        Assert.Equal(32768, KnownModels.Qwen25Coder14B.ContextWindowTokens);
        var resolved = new ResolvedModel(AiProvider.Ollama, KnownModels.Qwen25Coder14B.Id.Value, "http://127.0.0.1:11434/", null, "rev", Abilities.Text | Abilities.Tools, null, null);
        var descriptor = new ModelDescriptor("Ollama", resolved.Model, null, "rev", CapabilitySupport.Supported, CapabilitySupport.Unknown, CapabilitySupport.Unknown, ContextWindowTokens: KnownModels.Qwen25Coder14B.ContextWindowTokens);
        var chatOptions = InferenceMapping.CreateOptions(resolved, new InferenceOptions(Provider: new OllamaInferenceOptions(ContextWindowTokens: 16384)), descriptor);
        Assert.Equal(16384, chatOptions.AdditionalProperties!["num_ctx"]);
        Assert.Throws<ArgumentException>(() => InferenceMapping.CreateOptions(resolved, new InferenceOptions(Provider: new OllamaInferenceOptions(ContextWindowTokens: 65536)), descriptor));
    }
}
