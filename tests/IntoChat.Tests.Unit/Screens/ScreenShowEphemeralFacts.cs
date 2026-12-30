using IntoChat.Sdk.UI;
using IntoChat.Software.Files.Internal;
using IntoChat.Software.Memory.Internal;
using IntoChat.Software.Notes.Internal;
using Orleans.Runtime;
using Xunit;

namespace IntoChat.Tests.Unit.Screens;

public sealed class ScreenShowEphemeralFacts
{
    private sealed class CountingPersistentState<TState> : IPersistentState<TState>
        where TState : new()
    {
        public TState State { get; set; } = new();
        public string Etag { get; private set; } = string.Empty;
        public bool RecordExists { get; private set; }
        public int WriteCount { get; private set; }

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
            WriteCount++;
            RecordExists = true;
            Etag = Guid.NewGuid().ToString("N");
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task FilesScreen_LiveChange_Search_Uses_ShowEphemeral_With_Zero_Storage_Writes()
    {
        var state = new CountingPersistentState<FilesScreenState>();
        var screen = new FilesScreen(state, mounts: null);

        await screen.On(new FilesSearch("quarterly"));

        Assert.Equal(0, state.WriteCount);
        Assert.Equal("quarterly", state.State.SearchQuery);

        var published = await screen.Read();
        Assert.NotNull(published);
        Assert.Equal(1, published.Generation);
        Assert.Contains("quarterly", published.View.GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task BrainMemoryScreen_LiveChange_Search_And_Filter_Use_ShowEphemeral_With_Zero_Storage_Writes()
    {
        var state = new CountingPersistentState<BrainMemoryScreenState>();
        var screen = new BrainMemoryScreen(state);

        await screen.On(new MemoryScreenSearch("hotkey"));
        await screen.On(new MemoryScreenFilterKind("preference"));

        Assert.Equal(0, state.WriteCount);
        Assert.Equal("hotkey", state.State.SearchQuery);
        Assert.Equal("preference", state.State.ActiveKind);

        var published = await screen.Read();
        Assert.NotNull(published);
        Assert.True(published.Generation >= 1);
        Assert.Contains("hotkey", published.View.GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task NotesScreen_Search_Uses_ShowEphemeral_While_UpdateBody_Preserves_Durable_Persistence()
    {
        var state = new CountingPersistentState<NotesScreenState>();
        var screen = new NotesScreen(state);

        await screen.On(new NotesSearch("roadmap"));
        Assert.Equal(0, state.WriteCount);
        Assert.Equal("roadmap", state.State.SearchQuery);

        await screen.On(new NotesUpdateBody("# Updated roadmap body"));
        Assert.Equal(1, state.WriteCount);
    }

    [Fact]
    public async Task Benchmark_TenKeystroke_Search_Sequence_Records_Zero_Storage_Writes_After_ShowEphemeral()
    {
        var filesState = new CountingPersistentState<FilesScreenState>();
        var filesScreen = new FilesScreen(filesState, mounts: null);

        var memoryState = new CountingPersistentState<BrainMemoryScreenState>();
        var memoryScreen = new BrainMemoryScreen(memoryState);

        const string query = "0123456789";
        for (var i = 1; i <= query.Length; i++)
        {
            var partial = query[..i];
            await filesScreen.On(new FilesSearch(partial));
            await memoryScreen.On(new MemoryScreenSearch(partial));
        }

        // Before optimization: 10 keystrokes * Show() = 10 PersistentState.WriteStateAsync() calls per screen.
        // After optimization: ShowEphemeral() = 0 PersistentState.WriteStateAsync() calls.
        const int beforeWritesPerScreen = 10;
        Assert.Equal(0, filesState.WriteCount);
        Assert.Equal(0, memoryState.WriteCount);
        Assert.True(filesState.WriteCount < beforeWritesPerScreen);
        Assert.True(memoryState.WriteCount < beforeWritesPerScreen);

        var filesPublished = await filesScreen.Read();
        var memoryPublished = await memoryScreen.Read();
        Assert.NotNull(filesPublished);
        Assert.NotNull(memoryPublished);
        Assert.Equal(query, filesState.State.SearchQuery);
        Assert.Equal(query, memoryState.State.SearchQuery);
    }
}
