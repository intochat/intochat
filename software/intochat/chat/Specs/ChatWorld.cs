using System.Collections.Concurrent;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.AI.Models;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Software.Chat.Contracts;
using IntoChat.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Software.Chat.Specs;

public sealed class RecordingAgentTurnDispatcher : IAgentTurnDispatcher
{
    public ConcurrentQueue<(BrainId Brain, AgentTurnRequested Turn, ChatTurnMessage[] History)> Dispatched { get; } = new();
    public ConcurrentQueue<(BrainId Brain, AgentTurnCancelled Cancel)> Cancelled { get; } = new();

    public Task DispatchAsync(BrainId brain, AgentTurnRequested turn, ChatTurnMessage[] history, CancellationToken ct = default)
    {
        Dispatched.Enqueue((brain, turn, history));
        return Task.CompletedTask;
    }

    public Task CancelAsync(BrainId brain, AgentTurnCancelled cancel, CancellationToken ct = default)
    {
        Cancelled.Enqueue((brain, cancel));
        return Task.CompletedTask;
    }
}

public sealed class RecordingSignalSink : IGrainSignalSink
{
    public ConcurrentQueue<(NeuronId Source, Signal Signal, bool Ephemeral)> Published { get; } = new();

    public Task PublishAsync(NeuronId source, Signal signal, bool ephemeral = false, CancellationToken ct = default)
    {
        Published.Enqueue((source, signal, ephemeral));
        return Task.CompletedTask;
    }
}

public sealed class ChatWorld : IAsyncDisposable
{
    private SoftwareTestHarness<ChatSoftware>? _host;

    public BrainId OwnerBrain { get; } = new("owner");
    public RecordingAgentTurnDispatcher Dispatcher { get; } = new();
    public RecordingSignalSink SignalSink { get; } = new();

    public Dictionary<string, ChatThreadSummaryDto> ThreadsByName { get; } = new(StringComparer.OrdinalIgnoreCase);
    public ChatThreadSummaryDto? ActiveThread { get; set; }
    public string? ActiveReplyId { get; set; }
    public Exception? LastError { get; set; }

    public async Task BootAsync()
    {
        if (_host is not null)
        {
            return;
        }

        _host = await SoftwareTestHarness<ChatSoftware>.StartAsync(
            mode: SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: OwnerBrain.Value,
            configureFakes: services =>
            {
                services.AddSingleton<IAgentTurnDispatcher>(Dispatcher);
                services.AddSingleton<IGrainSignalSink>(SignalSink);
            });
    }

    public IChatHistory History => _host!.Brain.Get<IChatHistory>(new NeuronId(OwnerBrain, IChatHistory.TypeName, ChatDefaults.HistoryDefaultKey));

    public IConversation Conversation(string threadId) => _host!.Brain.Get<IConversation>(new NeuronId(OwnerBrain, IConversation.TypeName, threadId));

    public IScreen Screen => _host!.Brain.Get<IScreen>(new NeuronId(OwnerBrain, "app.ino", "default"));

    public ValueTask DisposeAsync() => _host?.DisposeAsync() ?? ValueTask.CompletedTask;
}
