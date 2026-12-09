using DigitalBrain.Capabilities;
using DigitalBrain.Testing;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Agents.Context;
using IntoChat.OS.Modules.AI.Agents.Context.Signals;
using IntoChat.OS.Modules.AI.Agents.Signals;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Models.Signals;

using IntoChat.OS.Tests;

namespace IntoChat.OS.Modules.AI.Tests;

// The plain AI neurons (06-05), one fact body per behaviour. The Unit tier runs each on TestOS; the Integration tier compiles
// this same file and runs each on TestOS and on SiloHost.Local, so the same fact holds on both runtimes (R4-05).
public sealed class AiNeuronFacts(AiFixture fixture) : IClassFixture<AiFixture>
{
    private static readonly TimeSpan Within = TimeSpan.FromSeconds(20);

    public static TheoryData<NeuronRuntimeKind> Kinds => AiFixture.Kinds;

    [Theory, MemberData(nameof(Kinds))]
    public async Task AgentContextReplacesRemovesStampsProvenanceEnforcesInterruptTrustAndRejectsTagOverflow(NeuronRuntimeKind kind)
    {
        var ct = TestContext.Current.CancellationToken;
        var runtime = await fixture.Runtime(kind);

        // Unstamped writer refused
        var unstamped = runtime.Get<IAgentContext>(runtime.Id("agent-context", "memory/context-unstamped-" + kind));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => unstamped.Set(new("working", "x", [])));

        using var person = runtime.As(Who.Person);
        var id = runtime.Id("agent-context", "memory/context-" + kind);
        var context = runtime.Get<IAgentContext>(id);

        await context.Set(new("working", "first", []));
        await context.Set(new("working", "second", ["notes"]));
        Assert.Equal("second", Assert.Single((await context.Read()).Entries).Text);
        await context.Remove("working");

        Assert.Empty((await context.Read()).Entries);
        Assert.Equal(2, (await runtime.WaitForSignals<ContextUpdated>(id, 2, Within, ct)).Count);
        Assert.Equal(3, Assert.Single(await runtime.WaitForSignals<ContextRemoved>(id, 1, Within, ct)).Revision);

        // User stamp
        var stampCtx = runtime.Get<IAgentContext>(runtime.Id("agent-context", "memory/context-stamp-" + kind));
        await WrittenBy(runtime, Who.Person, () => stampCtx.Set(new("working", "x", [])));
        var provenance = Assert.Single((await stampCtx.Read()).Entries).Provenance;
        Assert.Equal(("p1", "user"), (provenance!.Writer, provenance.Trust));

        // App stamp
        var appCtx = runtime.Get<IAgentContext>(runtime.Id("agent-context", "memory/context-app-" + kind));
        await WrittenBy(runtime, Who.App, () => appCtx.Set(new("working", "x", [])));
        Assert.Equal("notes", Assert.Single((await appCtx.Read()).Entries).Provenance!.Writer);

        // Model cannot interrupt
        var modelId = runtime.Id("agent-context", "memory/context-interrupt-" + kind);
        var modelCtx = runtime.Get<IAgentContext>(modelId);
        await WrittenBy(runtime, Who.Agent, () => modelCtx.Set(new("stop", "halt", [], [ContextTags.Interrupt])));
        var modelEntry = Assert.Single((await modelCtx.Read()).Entries);
        Assert.Equal((ContextTags.Interrupt, "model"), (Assert.Single(modelEntry.EffectiveTags), modelEntry.Provenance!.Trust));
        Assert.True(Assert.Single(await runtime.WaitForSignals<ContextUpdated>(modelId, 1, Within, ct)).Ignored);

        // Platform can interrupt
        var platId = runtime.Id("agent-context", "memory/context-platform-" + kind);
        var platCtx = runtime.Get<IAgentContext>(platId);
        await WrittenBy(runtime, Who.Kernel, () => platCtx.Set(new("stop", "halt", [], [ContextTags.Interrupt])));
        Assert.Equal("platform", Assert.Single((await platCtx.Read()).Entries).Provenance!.Trust);
        Assert.False(Assert.Single(await runtime.WaitForSignals<ContextUpdated>(platId, 1, Within, ct)).Ignored);

        // Tag overflow rejected
        var tagCtx = runtime.Get<IAgentContext>(runtime.Id("agent-context", "memory/context-tags-" + kind));
        await Assert.ThrowsAsync<ArgumentException>(() => tagCtx.Set(new("busy", "x", [], ["1", "2", "3", "4", "5", "6", "7", "8", "9"])));
    }

    // RT-01 opt-in reentrancy: [InterleavesWhen] lets Generate and Describe of one model neuron run together; every call still
    // journals its start and end once.
    [Theory, MemberData(nameof(Kinds))]
    public async Task TwoGenerationsOfOneModelRunTogetherAndEachIsJournaledOnce(NeuronRuntimeKind kind)
    {
        var ct = TestContext.Current.CancellationToken;
        var runtime = await fixture.Runtime(kind);
        using var person = runtime.As(Who.Person);
        var id = runtime.Id("ai.llm", "models");
        var model = runtime.Get<ILLM>(id);
        fixture.Inference.Expect(2);

        var answers = await Task.WhenAll(model.Generate(Ask("one"), ct), model.Generate(Ask("two"), ct));

        Assert.Equal(2, fixture.Inference.Overlap);
        Assert.All(answers, answer => Assert.Equal("ok", Assert.IsType<AiText>(Assert.Single(Assert.Single(answer.Messages).Content)).Text));
        var started = await runtime.WaitForSignals<InferenceStarted>(id, 2, Within, ct);
        var completed = await runtime.WaitForSignals<InferenceCompleted>(id, 2, Within, ct);
        Assert.Equal(started.Select(signal => signal.OperationId).Order(), completed.Select(signal => signal.OperationId).Order());
        Assert.All(started, signal => Assert.Equal($"{id.Brain.Value}/models", signal.NeuronId));
    }

    [Theory, MemberData(nameof(Kinds))]
    public async Task DescribeAnswersWhileAGenerationIsRunning(NeuronRuntimeKind kind)
    {
        var ct = TestContext.Current.CancellationToken;
        var runtime = await fixture.Runtime(kind);
        using var person = runtime.As(Who.Person);
        var model = runtime.Get<ILLM>(runtime.Id("ai.llm", "llm/" + KnownModels.Gpt56Luna.Id.Value));
        fixture.Inference.Expect(2);

        var held = model.Generate(Ask("held"), ct);
        var described = await model.Describe().WaitAsync(Within, ct);
        Assert.Equal("fake", described.Model);
        await model.Generate(Ask("release"), ct);
        await held;
    }

    [Theory, MemberData(nameof(Kinds))]
    public async Task MemoryNeuronCapturesEpisodesAndFactsAndRecallsByTopic(NeuronRuntimeKind kind)
    {
        var runtime = await fixture.Runtime(kind);
        using var person = runtime.As(Who.Person);
        var memory = runtime.Get<IMemory>(runtime.Id("ai.memory", "memory"));

        var ep = await memory.CaptureEpisode("user", "I prefer dark mode and clean C# apps", 5);
        var fact = await memory.RememberFact("preferences", "User prefers dark mode", 9);

        Assert.NotEmpty(ep.Id);
        Assert.NotEmpty(fact.Id);

        var recalled = await memory.Recall("dark mode", 5);
        Assert.Equal(2, recalled.Length);
        Assert.Contains(recalled, hit => hit.Kind == "fact");
        Assert.Contains(recalled, hit => hit.Kind == "episode");
    }

    // The stamp lives in the async-local of the Task.Run, so it never leaks into the next fact.
    private static Task WrittenBy(INeuronRuntime runtime, Who who, Func<Task> write) => Task.Run(() =>
    {
        runtime.As(who, "p1", "a1", app: "notes");
        return write();
    });

    private static InferenceRequest Ask(string text) => new([new("user", [new AiText(text)])]);
}
