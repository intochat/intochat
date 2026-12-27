using IntoChat.Software.Assistant.Contracts;
using ModelRole = IntoChat.Sdk.AI.ModelRole;
using System.Runtime.CompilerServices;
using IntoChat.Sdk.Tools.Agents;
using IntoChat.Sdk.Tools.Agents.Tools;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Models;
using IntoChat.Software.Assistant.Internal;
using IntoChat.Software.Assistant.Internal.Providers;
using IntoChat.Sdk.Tools.Work;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Audio;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.Memory;
using IntoChat.Testing;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Software.Assistant.Specs;

public sealed class ScriptedChatClient(params ChatResponseUpdate[] updates) : IChatClient
{
    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
        => Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, string.Concat(updates.Select(u => u.Text)))));

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        foreach (var u in updates)
        {
            await Task.Yield();
            yield return u;
        }
    }

    public object? GetService(Type serviceType, object? serviceKey = null) => null;
    public void Dispose() { }
}

internal sealed class FakeProviderChatClientFactory : IProviderChatClientFactory
{
    public bool ThrowNoProvider { get; set; }
    public string ModelId { get; set; } = "openrouter/auto";
    public ChatResponseUpdate[] Updates { get; set; } =
    [
        new ChatResponseUpdate(ChatRole.Assistant, [new TextReasoningContent("Analyzing prompt...")]),
        new ChatResponseUpdate(ChatRole.Assistant, "Hello from auto-routed model!"),
    ];

    public Task<(IChatClient Client, string ModelId)> CreateAsync(BrainId brain, ModelRole role, ModelId? explicitModel, CancellationToken ct = default)
    {
        if (ThrowNoProvider)
        {
            throw new NoProviderConfiguredException();
        }

        return Task.FromResult<(IChatClient, string)>((new ScriptedChatClient(Updates), explicitModel?.Value ?? ModelId));
    }
}

public sealed class AssistantWorld : IAsyncDisposable
{
    private SoftwareTestHarness<AssistantSoftware>? _host;

    internal FakeProviderChatClientFactory ClientFactory { get; } = new();
    public AiAskResult? LastResult { get; set; }
    public ToolApprovalStatus? LastApproval { get; set; }
    public OrchestrationRunDto? ActiveRun { get; set; }

    public async Task BootAsync()
    {
        if (_host is not null)
        {
            return;
        }

        _host = await SoftwareTestHarness<AssistantSoftware>.StartAsync(
            mode: SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: "owner",
            configureFakes: services =>
            {
                services.Replace(ServiceDescriptor.Singleton<IProviderChatClientFactory>(ClientFactory));
                services.Configure<AssistantOptions>(o => o.EnableSystemOneFastPath = false);
            });
    }

    public IAiAsk AskGrain(string conversationId = "c-1")
        => _host!.Brain.Get<IAiAsk>(Internal.Assistant.KeyFor("ino", conversationId));

    public IToolApprovalPolicy ToolPolicy(string conversationId = "c-1")
        => _host!.Brain.Get<IToolApprovalPolicy>(IToolApprovalPolicy.Key(conversationId));

    public IOrchestrator Orchestrator => _host!.Brain.Get<IOrchestrator>("index");

    public IAiModels Models => _host!.Brain.Get<IAiModels>(IAiModels.DefaultKey);

    public ValueTask DisposeAsync() => _host?.DisposeAsync() ?? ValueTask.CompletedTask;
}
