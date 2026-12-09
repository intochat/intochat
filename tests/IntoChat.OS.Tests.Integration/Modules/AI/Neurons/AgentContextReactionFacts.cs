using IntoChat.OS.Tests;
using System.Runtime.CompilerServices;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Connections.Integrations;
using DigitalBrain.Runtime.Orleans.Capabilities;
using DigitalBrain.Testing;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Agents.Context;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Runtime.Http.Surface;

namespace IntoChat.OS.Modules.AI.Tests.Integration;

// A conversation follows the contexts its agents list and blocks on a trusted interrupt. A turn needs the model loop, which
// reaches contexts through the silo's grain factory, so these facts run on the silo runtime only.
public sealed class AgentContextReactionFacts(AiFixture fixture) : IClassFixture<AiFixture>
{
    private static readonly TimeSpan Within = TimeSpan.FromSeconds(20);

    [Fact]
    public async Task ATrustedInterruptCancelsTheActiveRun()
    {
        var ct = TestContext.Current.CancellationToken;
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var runtime = await Start(ct, started);
        using var person = runtime.As(Who.Person);
        var conversation = await Conversation(runtime, ContextKeys.Of(runtime.Brain.Value, "cancel"));

        await conversation.Say("hello");
        await started.Task.WaitAsync(Within, ct);
        await Until(conversation, view => view.Active is not null, ct);
        await Interrupt(runtime, "cancel", ct);

        var view = await Until(conversation, view => view.Blocked && view.Active is null && view.Runs.Length > 0, ct);
        Assert.Equal(AgentRunStatus.Cancelled, Assert.Single(view.Runs).Status);
        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() => conversation.Say("again"));
        Assert.Equal("Blocked: halt now", refused.Message);
    }

    [Fact]
    public async Task ARelativeContextKeyBlocksTheConversation()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var runtime = await Start(ct);
        using var person = runtime.As(Who.Person);
        var conversation = await Conversation(runtime, "context/relative-x");

        await Interrupt(runtime, "relative-x", ct);
        Assert.True((await Until(conversation, view => view.Blocked, ct)).Blocked);

        using (runtime.Edge.EnterKernel(runtime.Brain)) { await runtime.Get<IAgentContext>(ContextId(runtime, "relative-x")).Remove("stop"); }
        Assert.False((await Until(conversation, view => !view.Blocked, ct)).Blocked);
    }

    [Fact]
    public async Task AnInterruptSetBeforeTheAgentIsSeatedBlocks()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var runtime = await Start(ct);
        using var person = runtime.As(Who.Person);
        await Interrupt(runtime, "recompute", ct);
        var conversation = await Conversation(runtime, ContextKeys.Of(runtime.Brain.Value, "recompute"));
        Assert.True((await Until(conversation, view => view.Blocked, ct)).Blocked);

        using (runtime.Edge.EnterKernel(runtime.Brain)) { await runtime.Get<IAgentContext>(ContextId(runtime, "recompute")).Remove("stop"); }

        Assert.False((await Until(conversation, view => !view.Blocked, ct)).Blocked);
    }

    private static Task<ConversationView> Until(IConversation conversation, Func<ConversationView, bool> done, CancellationToken ct)
        => AsyncWait.ForValueAsync(() => conversation.Read(), done, timeout: Within, ct: ct);

    private static async Task<IConversation> Conversation(INeuronRuntime runtime, string context)
    {
        var conversation = runtime.Get<IConversation>(runtime.Id(IConversation.Type, IConversation.KeyOf(ConversationId.New())));
        await conversation.Seat("ino", new AgentDefinition { Contexts = [context] });
        return conversation;
    }

    private static Task Interrupt(INeuronRuntime runtime, string name, CancellationToken ct) => Task.Run(async () =>
    {
        using var _ = runtime.Edge.EnterKernel(runtime.Brain);
        await runtime.Get<IAgentContext>(ContextId(runtime, name)).Set(new("stop", "halt now", [], [ContextTags.Interrupt]));
    }, ct);

    private static NeuronId ContextId(INeuronRuntime runtime, string name) => runtime.Id("agent-context", "context/" + name);

    // Streams a first word, signals the barrier, then waits until the run is cancelled.
    private static async IAsyncEnumerable<ChatResponseUpdate> Endless(
        TaskCompletionSource? started,
        [EnumeratorCancellation] CancellationToken ct)
    {
        yield return new ChatResponseUpdate(ChatRole.Assistant, "thinking");
        started?.TrySetResult();
        await Task.Delay(Timeout.InfiniteTimeSpan, TimeProvider.System, ct);
    }

    private async Task<INeuronRuntime> Start(CancellationToken ct, TaskCompletionSource? started = null)
        => await fixture.Start(NeuronRuntimeKind.Silo, ct, siloServices: services =>
        {
            services.AddSingleton<IChatClient>(StubChatClient.StreamingOnly((_, _, token) => Endless(started, token)));
            // The loop resolves the surface for every turn but touches it only when a contract is composed; these turns compose none.
            services.AddSingleton(new NeuronSurface());
            services.AddSingleton<IAiCredentials, NoProviders>();
            services.AddSingleton<ISecretRedactor, NoSecrets>();
            services.AddOptions<AIOptions>();
            services.AddSingleton<ModelCatalog>();
            services.AddSingleton(new IntoChat.OS.Host.Conversations.ConversationDefaults(DefaultAgentId: "ino"));
        });

    private sealed class NoProviders : IAiCredentials
    {
        public Task<IntegrationSnapshot> StatusOf(string integrationId, CancellationToken cancellationToken = default)
            => Task.FromResult(new IntegrationSnapshot { IntegrationId = integrationId, Status = IntegrationStatus.Unconfigured });

        public Task<long> GenerationOf(string integrationId, CancellationToken cancellationToken = default) => Task.FromResult(0L);

        public Task<ReleasedIntegration> MaterializeAsync(string integrationId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<string> ReleaseSecretAsync(string integrationId, string field, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<string?> BrainKey(string brainId, AiProvider provider, CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
    }

    // The run masks what it stores and announces; with no vault there is nothing to mask.
    private sealed class NoSecrets : ISecretRedactor
    {
        public ValueTask<string?> Redact(string? text, CancellationToken cancellationToken) => ValueTask.FromResult(text);

        public ValueTask<int> TailLength(CancellationToken cancellationToken) => ValueTask.FromResult(0);
    }
}
