using IntoChat.Tests;
using IntoChat.Tests.Integration;
using IntoChat.Testing;
using IntoChat.Chat;
using IntoChat.Modules.AI.Agents;
using IntoChat.Modules.AI.Agents.Context;
using IntoChat.Modules.AI.Memory;
using IntoChat.Modules.AI.Models;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using IntoChat.Capabilities.Secrets;
using IntoChat.Host.Http.Surface;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Modules.AI.Tests.Integration;

// A conversation's agent writes its memory recall into contexts it lists, so it reaches the model.
// A turn needs the model loop, which reaches contexts through the silo's grain factory: silo runtime only.
public sealed class AgentContextProducerFacts(AiFixture fixture) : IClassFixture<AiFixture>
{
    private static readonly TimeSpan Within = TimeSpan.FromSeconds(20);

    [Fact]
    public async Task RecallIsWrittenBeforeTheTurnReads()
    {
        var ct = TestContext.Current.CancellationToken;
        var client = StubChatClient.Replying("ok");
        await using var runtime = await Start(client, ct);
        using var person = runtime.As(Who.Person);
        await runtime.Get<IBrainMemory>(runtime.Id(IBrainMemory.NeuronType, IBrainMemory.DefaultKey))
            .RememberFactOrRule("preferences", "User prefers dark mode", "preference", importance: 9, ct: ct);
        var conversation = await Conversation(runtime, new() { Contexts = [ContextKeys.Of(runtime.Brain.Value, "memory.recall")] });

        _ = await IntegrationTestHelpers.SayThreadAsync(runtime.Services, conversation, "dark mode", ct: ct);
        await Settled(runtime, conversation, 1, ct);

        var reqIndex = client.Requests.Count - 1;
        var system = client.Requests[reqIndex].Where(message => message.Role == ChatRole.System).Select(message => message.Text).ToArray();
        var instr = client.RequestInstructions[reqIndex] ?? string.Empty;
        Assert.True(
            system.Any(text => text.Contains("User prefers dark mode", StringComparison.Ordinal))
            || instr.Contains("User prefers dark mode", StringComparison.Ordinal),
            $"Expected recalled memory in system/instructions. System=[{string.Join(" | ", system)}], Instructions={instr}");
        var snapshot = await runtime.Get<IAgentContext>(runtime.Id("agent-context", "context/memory.recall")).Read();
        Assert.Single(snapshot.Entries, entry => entry.Name == "recall");
    }

    private static async Task<NeuronId> Conversation(INeuronRuntime runtime, AgentDefinition definition)
    {
        var conversation = ChatDefaults.ThreadId(runtime.Brain, ConversationId.New());
        await IntegrationTestHelpers.SeatAgentAsync(runtime.Services, conversation, "ino", definition, ct: TestContext.Current.CancellationToken);
        return conversation;
    }

    private static Task Settled(INeuronRuntime runtime, NeuronId conversation, int runs, CancellationToken ct)
        => AsyncWait.ForValueAsync(
            () => IntegrationTestHelpers.ReadThreadAsync(runtime.Services, conversation, ct: ct),
            view => view.Active is null && view.Runs.Length >= runs,
            timeout: Within,
            ct: ct);

    private async Task<INeuronRuntime> Start(StubChatClient client, CancellationToken ct)
        => await fixture.Start(NeuronRuntimeKind.Silo, ct, siloServices: services =>
        {
            services.RemoveAll<IntoChat.Modules.AI.Models.IModelInference>();
            services.AddSingleton<IChatClient>(client);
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
