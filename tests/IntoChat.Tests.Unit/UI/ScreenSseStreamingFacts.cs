using System.Collections.Concurrent;
using System.Text.Json;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Controls;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Theme;
using IntoChat.Testing;
using Xunit;

namespace IntoChat.Tests.Unit.UI;

public sealed class ScreenSseStreamingFacts
{
    private sealed record TestCounterState(int Count = 0, string EphemeralNote = "")
    {
        public TestCounterState() : this(0, "") { }
    }

    private sealed class TestCounterScreen(InMemoryNeuronState<TestCounterState> state)
        : Screen<TestCounterState>(state)
    {
        public Task IncrementAsync() => Show(State with { Count = State.Count + 1 });

        public Task SetNoteEphemeralAsync(string note) => ShowEphemeral(State with { EphemeralNote = note });

        protected override View Render(TestCounterState s)
            => new("Counter", Layout.VStack(Space.Sm, new Text($"count={s.Count};note={s.EphemeralNote}")));
    }

    private sealed class RecordingObserver : IScreenViewObserver
    {
        public ConcurrentQueue<PublishedView> Received { get; } = new();

        public void OnViewChanged(PublishedView view) => Received.Enqueue(view);
    }

    [Fact]
    public async Task ScreenPushesPublishedViewsToObserversOnShowAndShowEphemeralAndStopsAfterUnsubscribe()
    {
        var screen = new TestCounterScreen(new InMemoryNeuronState<TestCounterState>());
        var observer = new RecordingObserver();

        _ = await screen.Open();
        await screen.SubscribeView(observer);

        await screen.IncrementAsync();
        await screen.SetNoteEphemeralAsync("typing");

        Assert.Equal(2, observer.Received.Count);
        Assert.True(observer.Received.TryDequeue(out var first));
        Assert.Contains("count=1;note=", first.View.GetRawText(), StringComparison.Ordinal);
        Assert.True(observer.Received.TryDequeue(out var second));
        Assert.Contains("count=1;note=typing", second.View.GetRawText(), StringComparison.Ordinal);

        await screen.UnsubscribeView(observer);
        await screen.IncrementAsync();

        Assert.Empty(observer.Received);
    }
}
