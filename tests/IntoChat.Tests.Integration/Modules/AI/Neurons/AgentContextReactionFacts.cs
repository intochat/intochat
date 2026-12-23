using IntoChat.Tests;
using IntoChat.Tests.Integration;
using System.Runtime.CompilerServices;
using IntoChat.Testing;
using IntoChat.Chat;
using IntoChat.Modules.AI.Agents;
using IntoChat.Modules.AI.Agents.Context;
using IntoChat.Modules.AI.Models;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using IntoChat.Capabilities.Secrets;
using IntoChat.Host.Http.Surface;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Modules.AI.Tests.Integration;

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

        _ = await IntegrationTestHelpers.SayThreadAsync(runtime.Services, conversation, "hello", ct: ct);
        await started.Task.WaitAsync(Within, ct);
        await Until(runtime, conversation, view => view.Active is not null, ct);
        await Interrupt(runtime, "cancel", ct);

        var view = await Until(runtime, conversation, view => view.Blocked && view.Active is null && view.Runs.Length > 0, ct);
        Assert.Equal(AgentRunStatus.Cancelled, Assert.Single(view.Runs).Status);
        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() => IntegrationTestHelpers.SayThreadAsync(runtime.Services, conversation, "again", ct: ct));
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
        Assert.True((await Until(runtime, conversation, view => view.Blocked, ct)).Blocked);

        using (runtime.Edge.EnterKernel(runtime.Brain)) { await runtime.Get<IAgentContext>(ContextId(runtime, "relative-x")).Remove("stop"); }
        Assert.False((await Until(runtime, conversation, view => !view.Blocked, ct)).Blocked);
    }

    [Fact]
    public async Task AnInterruptSetBeforeTheAgentIsSeatedBlocks()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var runtime = await Start(ct);
        using var person = runtime.As(Who.Person);
        await Interrupt(runtime, "recompute", ct);
        var conversation = await Conversation(runtime, ContextKeys.Of(runtime.Brain.Value, "recompute"));
        Assert.True((await Until(runtime, conversation, view => view.Blocked, ct)).Blocked);

        using (runtime.Edge.EnterKernel(runtime.Brain)) { await runtime.Get<IAgentContext>(ContextId(runtime, "recompute")).Remove("stop"); }

        Assert.False((await Until(runtime, conversation, view => !view.Blocked, ct)).Blocked);
    }

    private static Task<ConversationView> Until(INeuronRuntime runtime, NeuronId conversation, Func<ConversationView, bool> done, CancellationToken ct)
        => AsyncWait.ForValueAsync(() => IntegrationTestHelpers.ReadThreadAsync(runtime.Services, conversation, ct: ct), done, timeout: Within, ct: ct);

    private static async Task<NeuronId> Conversation(INeuronRuntime runtime, string context)
    {
        var conversation = ChatDefaults.ThreadId(runtime.Brain, ConversationId.New());
        await IntegrationTestHelpers.SeatAgentAsync(runtime.Services, conversation, "ino", new AgentDefinition { Contexts = [context] }, ct: TestContext.Current.CancellationToken);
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
            services.RemoveAll<IntoChat.Modules.AI.Models.IModelInference>();
            services.AddSingleton<IChatClient>(StubChatClient.StreamingOnly((_, _, token) => Endless(started, token)));
            services.AddSingleton(new NeuronSurface());
            services.AddSingleton<ICredentialResolver, NoProviders>();
            services.AddSingleton<ISecretRedactor, NoSecrets>();
            services.AddOptions<AiRuntimeOptions>();
            services.AddSingleton<ModelCatalog>();
        });

    private sealed class NoProviders : ICredentialResolver
    {
        public ValueTask<ResolvedCredentials> ResolveAsync(BrainId? brainId, AiProvider provider, CancellationToken ct = default)
            => ValueTask.FromResult(new ResolvedCredentials(null));
    }

    // The run masks what it stores and announces; with no vault there is nothing to mask.
    private sealed class NoSecrets : ISecretRedactor
    {
        public ValueTask<string?> Redact(string? text, CancellationToken cancellationToken) => ValueTask.FromResult(text);

        public ValueTask<int> TailLength(CancellationToken cancellationToken) => ValueTask.FromResult(0);
    }
}
