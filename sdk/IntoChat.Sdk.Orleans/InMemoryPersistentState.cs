using IntoChat;
using IntoChat.Sdk.Identity;
using Orleans.Runtime;

namespace IntoChat.Sdk.Orleans;

public sealed class InMemoryPersistentState<TState> : IPersistentState<TState>
    where TState : new()
{
    public TState State { get; set; } = new();
    public string Etag { get; private set; } = string.Empty;
    public bool RecordExists { get; private set; }

    public Task ClearStateAsync()
    {
        State = new TState();
        RecordExists = false;
        Etag = string.Empty;
        return Task.CompletedTask;
    }

    public Task ReadStateAsync() => Task.CompletedTask;

    public Task WriteStateAsync()
    {
        RecordExists = true;
        Etag = Guid.NewGuid().ToString("N");
        return Task.CompletedTask;
    }
}
