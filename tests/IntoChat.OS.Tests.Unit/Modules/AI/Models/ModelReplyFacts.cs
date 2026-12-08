using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Models;

namespace IntoChat.OS.Tests.Unit.Modules.AI.Models;

public sealed record ReplyShape(string Name, int Count);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(ReplyShape))]
public sealed partial class ReplyShapeJson : JsonSerializerContext;

// ModelReply.Ask: T's schema goes as the response schema only to a model that declares structured output, otherwise in the
// prompt; one tolerant reader; one standard correction for a reply it cannot use.
public sealed class ModelReplyFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly AiMessage[] Question =
    [
        new("system", [new AiText("You count things.")]),
        new("user", [new AiText("Count the apples.")]),
    ];

    private sealed class ScriptedInference(CapabilitySupport structured, params string[] replies) : IModelInference
    {
        private readonly Queue<string> _replies = new(replies);

        public List<InferenceRequest> Requests { get; } = [];

        public bool HasProfile(string name) => false;

        public Task<ModelDescriptor> Describe(ModelSelection? selection, ModelId? model, CancellationToken cancellationToken, string? brainId)
            => Task.FromResult(new ModelDescriptor("OpenAI", "m", null, "r", CapabilitySupport.Supported, CapabilitySupport.Unsupported, structured));

        public Task<InferenceResult> Generate(InferenceRequest request, ModelId? model, CancellationToken cancellationToken, string? brainId)
        {
            Requests.Add(request);
            var reply = _replies.TryDequeue(out var next) ? next : throw new InvalidOperationException("no scripted reply");
            return Task.FromResult(new InferenceResult([new AiMessage("assistant", [new AiText(reply)])], "stop", null, null, "m"));
        }

        public IAsyncEnumerable<InferenceUpdate> GenerateStreaming(InferenceRequest request, ModelId? model, CancellationToken cancellationToken, string? brainId)
            => throw new NotSupportedException();
    }

    private static string TextOf(AiMessage message) => string.Concat(message.Content.OfType<AiText>().Select(static text => text.Text));

    [Fact]
    public async Task ModelReply_EnforcesStructuredSchemaPromptFallbackTolerantParsingCorrectionsProseAndAnswer()
    {
        var supported = new ScriptedInference(CapabilitySupport.Supported, """{"name":"apples","count":3}""");
        Assert.Equal(new ReplyShape("apples", 3), await ModelReply.Ask(supported, Question, null, ReplyShapeJson.Default.ReplyShape, ModelReply.Corrections, Ct));
        Assert.Equal(ModelReply.Schema(ReplyShapeJson.Default.ReplyShape), Assert.Single(supported.Requests).Options?.ResponseSchemaJson);

        foreach (var cap in new[] { CapabilitySupport.Unsupported, CapabilitySupport.Unknown })
        {
            var promptModel = new ScriptedInference(cap, """{"name":"apples","count":3}""");
            await ModelReply.Ask(promptModel, Question, null, ReplyShapeJson.Default.ReplyShape, ModelReply.Corrections, Ct);
            var req = Assert.Single(promptModel.Requests);
            Assert.Null(req.Options?.ResponseSchemaJson);
            Assert.Equal(["system", "system", "user"], req.Messages.Select(static m => m.Role));
        }

        foreach (var valid in new[] { """{"name":"apples","count":3}""", "```json\n{\"name\":\"apples\",\"count\":3}\n```", "Here it is: {\"name\":\"apples\",\"count\":3} and }" })
        {
            Assert.Equal(new ReplyShape("apples", 3), ModelReply.Parse(valid, ReplyShapeJson.Default.ReplyShape));
        }
        foreach (var invalid in new[] { """{"name":"apples","count":""", "no object here", """{"name":"apples","count":"many"}""" })
        {
            Assert.Throws<InvalidDataException>(() => ModelReply.Parse(invalid, ReplyShapeJson.Default.ReplyShape));
        }

        var correctedModel = new ScriptedInference(CapabilitySupport.Supported, "I think three.", """{"name":"apples","count":3}""");
        Assert.Equal(3, (await ModelReply.Ask(correctedModel, Question, null, ReplyShapeJson.Default.ReplyShape, ModelReply.Corrections, Ct)).Count);
        Assert.Equal(2, correctedModel.Requests.Count);

        var spentModel = new ScriptedInference(CapabilitySupport.Supported, """{"name":"apples","count":-1}""", """{"name":"apples","count":-2}""");
        var err = await Assert.ThrowsAsync<InvalidDataException>(() => ModelReply.Ask(spentModel, Question, null, ReplyShapeJson.Default.ReplyShape, ModelReply.Corrections, Ct,
            check: shape => shape.Count < 0 ? $"count {shape.Count} is negative." : null));
        Assert.Equal("count -2 is negative.", err.Message);

        var zeroCorr = new ScriptedInference(CapabilitySupport.Supported, "nope");
        await Assert.ThrowsAsync<InvalidDataException>(() => ModelReply.Ask(zeroCorr, Question, null, ReplyShapeJson.Default.ReplyShape, 0, Ct));
        Assert.Single(zeroCorr.Requests);

        var proseModel = new ScriptedInference(CapabilitySupport.Supported, "REFUSE: no apples here");
        var proseReply = await ModelReply.Ask(proseModel, Question, null, ReplyShapeJson.Default.ReplyShape, ModelReply.Corrections, Ct,
            prose: text => text.StartsWith("REFUSE:", StringComparison.Ordinal) ? new ReplyShape(text, 0) : null);
        Assert.Equal("REFUSE: no apples here", proseReply.Name);

        var answerModel = new ScriptedInference(CapabilitySupport.Unsupported, " four lines ", "plain");
        Assert.Equal("four lines", await ModelReply.Answer((req, ct) => answerModel.Generate(req, null, ct, null), "You are a poet.", "Rain?", Ct));
        Assert.Equal("plain", await ModelReply.Answer((req, ct) => answerModel.Generate(req, null, ct, null), " ", "Rain?", Ct));
        Assert.Equal("first \nsecond", await ModelReply.Answer((_, _) => Task.FromResult(new InferenceResult([new AiMessage("assistant", [new AiText("first "), new AiText("second")])], "stop", null, null, "m")), null, "Rain?", Ct));
    }
}
