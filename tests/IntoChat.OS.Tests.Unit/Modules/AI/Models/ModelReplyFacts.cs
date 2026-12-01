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
    public async Task AModelThatDeclaresStructuredOutputGetsTheSchemaAsTheResponseSchema()
    {
        var model = new ScriptedInference(CapabilitySupport.Supported, """{"name":"apples","count":3}""");

        var reply = await ModelReply.Ask(model, Question, null, ReplyShapeJson.Default.ReplyShape, ModelReply.Corrections, Ct);

        Assert.Equal(new ReplyShape("apples", 3), reply);
        var request = Assert.Single(model.Requests);
        Assert.Equal(ModelReply.Schema(ReplyShapeJson.Default.ReplyShape), request.Options?.ResponseSchemaJson);
        Assert.Equal(Question.Length, request.Messages.Count);
    }

    [Theory]
    [InlineData(CapabilitySupport.Unsupported)]
    [InlineData(CapabilitySupport.Unknown)]
    public async Task AModelThatDoesNotDeclareItGetsTheSchemaInThePrompt(CapabilitySupport structured)
    {
        var model = new ScriptedInference(structured, """{"name":"apples","count":3}""");

        await ModelReply.Ask(model, Question, null, ReplyShapeJson.Default.ReplyShape, ModelReply.Corrections, Ct);

        var request = Assert.Single(model.Requests);
        Assert.Null(request.Options?.ResponseSchemaJson);
        Assert.Equal(["system", "system", "user"], request.Messages.Select(static message => message.Role));
        Assert.Equal("You count things.", TextOf(request.Messages[0]));
        Assert.Contains(ModelReply.Schema(ReplyShapeJson.Default.ReplyShape), TextOf(request.Messages[1]), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{"name":"apples","count":3}""")]
    [InlineData("```json\n{\"name\":\"apples\",\"count\":3}\n```")]
    [InlineData("Here it is: {\"name\":\"apples\",\"count\":3} and the closing brace } of my note.")]
    public void AFencedOrPrefacedReplyReadsAsItsFirstCompleteObject(string reply)
        => Assert.Equal(new ReplyShape("apples", 3), ModelReply.Parse(reply, ReplyShapeJson.Default.ReplyShape));

    [Theory]
    [InlineData("""{"name":"apples","count":""")]
    [InlineData("no object here")]
    [InlineData("""{"name":"apples","count":"many"}""")]
    public void ATruncatedMissingOrMisshapenObjectIsInvalidData(string reply)
        => Assert.Throws<InvalidDataException>(() => ModelReply.Parse(reply, ReplyShapeJson.Default.ReplyShape));

    [Fact]
    public async Task AnUnusableReplyGetsOneStandardCorrection()
    {
        var model = new ScriptedInference(CapabilitySupport.Supported, "I think three.", """{"name":"apples","count":3}""");

        var reply = await ModelReply.Ask(model, Question, null, ReplyShapeJson.Default.ReplyShape, ModelReply.Corrections, Ct);

        Assert.Equal(3, reply.Count);
        Assert.Equal(2, model.Requests.Count);
        var corrected = model.Requests[1].Messages;
        Assert.Equal("I think three.", TextOf(corrected[^2]));
        Assert.Equal(ModelReply.Correction("The reply contains no JSON object."), TextOf(corrected[^1]));
    }

    [Fact]
    public async Task WhenTheCorrectionsAreSpentTheLastProblemIsThrown()
    {
        var model = new ScriptedInference(CapabilitySupport.Supported, """{"name":"apples","count":-1}""", """{"name":"apples","count":-2}""", "unused");

        var error = await Assert.ThrowsAsync<InvalidDataException>(() => ModelReply.Ask(model, Question, null, ReplyShapeJson.Default.ReplyShape,
            ModelReply.Corrections, Ct, check: shape => shape.Count < 0 ? $"count {shape.Count} is negative." : null));

        Assert.Equal("count -2 is negative.", error.Message);
        Assert.Equal(1 + ModelReply.Corrections, model.Requests.Count);
        Assert.Contains("count -1 is negative.", TextOf(model.Requests[1].Messages[^1]), StringComparison.Ordinal);
    }

    [Fact]
    public async Task NoCorrectionsMeansOneCall()
    {
        var model = new ScriptedInference(CapabilitySupport.Supported, "nope", "unused");

        await Assert.ThrowsAsync<InvalidDataException>(() => ModelReply.Ask(model, Question, null, ReplyShapeJson.Default.ReplyShape, 0, Ct));

        Assert.Single(model.Requests);
    }

    [Fact]
    public async Task AProseReaderAnswersAReplyWithNoObjectWithoutACorrection()
    {
        var model = new ScriptedInference(CapabilitySupport.Supported, "REFUSE: no apples here");

        var reply = await ModelReply.Ask(model, Question, null, ReplyShapeJson.Default.ReplyShape, ModelReply.Corrections, Ct,
            prose: text => text.StartsWith("REFUSE:", StringComparison.Ordinal) ? new ReplyShape(text, 0) : null);

        Assert.Equal("REFUSE: no apples here", reply.Name);
        Assert.Single(model.Requests);
    }

    // The one-shot ask shared by IAgentAsk and the sandbox's IAi: blank instructions send no system message, and the reply's
    // text parts are read as one trimmed string.
    [Fact]
    public async Task Answer_sends_instructions_only_when_given_and_reads_the_text()
    {
        var model = new ScriptedInference(CapabilitySupport.Unsupported, " four lines ", "plain");

        Assert.Equal("four lines", await ModelReply.Answer((request, ct) => model.Generate(request, null, ct, null), "You are a poet.", "Rain?", Ct));
        Assert.Equal("plain", await ModelReply.Answer((request, ct) => model.Generate(request, null, ct, null), " ", "Rain?", Ct));

        Assert.Equal(["system", "user"], model.Requests[0].Messages.Select(static message => message.Role));
        Assert.Equal(["user"], model.Requests[1].Messages.Select(static message => message.Role));
    }

    [Fact]
    public async Task Answer_joins_the_reply_text_parts_with_a_newline()
    {
        static Task<InferenceResult> Generate(InferenceRequest request, CancellationToken ct)
            => Task.FromResult(new InferenceResult([new AiMessage("assistant", [new AiText("first "), new AiText("second")])], "stop", null, null, "m"));

        Assert.Equal("first \nsecond", await ModelReply.Answer(Generate, null, "Rain?", Ct));
    }
}
