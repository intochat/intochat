using System.Collections.Concurrent;
using System.Net.ServerSentEvents;
using System.Text;
using System.Text.Json;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Controls;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Theme;
using IntoChat.Testing;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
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
        public int FirstObserverHookCalls { get; private set; }
        public int LastObserverHookCalls { get; private set; }

        public Task IncrementAsync() => Show(State with { Count = State.Count + 1 });

        public Task SetNoteEphemeralAsync(string note) => ShowEphemeral(State with { EphemeralNote = note });

        protected override Task OnViewObserverSubscribedAsync(int count)
        {
            FirstObserverHookCalls++;
            return Task.CompletedTask;
        }

        protected override Task OnViewObserverUnsubscribedAsync(int count)
        {
            LastObserverHookCalls++;
            return Task.CompletedTask;
        }

        protected override View Render(TestCounterState s)
            => new("Counter", Layout.VStack(Space.Sm, new Text($"count={s.Count};note={s.EphemeralNote}")));
    }

    private sealed class RecordingObserver : IScreenViewObserver
    {
        public ConcurrentQueue<PublishedView> Received { get; } = new();

        public Task OnViewChanged(PublishedView view)
        {
            Received.Enqueue(view);
            return Task.CompletedTask;
        }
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

    [Fact]
    public async Task ScreenFiresObserverLifecycleHooksOnlyOnZeroToOneAndOneToZeroTransitions()
    {
        var screen = new TestCounterScreen(new InMemoryNeuronState<TestCounterState>());
        var first = new RecordingObserver();
        var second = new RecordingObserver();

        _ = await screen.Open();
        await screen.SubscribeView(first);
        await screen.SubscribeView(second);
        Assert.Equal(1, screen.FirstObserverHookCalls);
        Assert.Equal(0, screen.LastObserverHookCalls);

        await screen.UnsubscribeView(first);
        Assert.Equal(0, screen.LastObserverHookCalls);

        await screen.UnsubscribeView(second);
        Assert.Equal(1, screen.LastObserverHookCalls);
    }

    [Fact]
    public async Task TypedResultsServerSentEventsEmitsRawSseItemWithoutDoubleWrapping()
    {
        static async IAsyncEnumerable<SseItem<string>> Stream()
        {
            await Task.Yield();
            yield return new SseItem<string>("{\"alias\":\"app.ino\",\"generation\":47,\"view\":{\"title\":\"IntoChat\"}}", eventType: "view")
            {
                EventId = "47",
            };
        }

        var http = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection().BuildServiceProvider(),
        };
        using var body = new MemoryStream();
        http.Response.Body = body;

        var result = TypedResults.ServerSentEvents(Stream());
        await result.ExecuteAsync(http);

        var wire = Encoding.UTF8.GetString(body.ToArray());
        Assert.Contains("event: view", wire, StringComparison.Ordinal);
        Assert.Contains("id: 47", wire, StringComparison.Ordinal);
        Assert.Contains("data: {\"alias\":\"app.ino\",\"generation\":47", wire, StringComparison.Ordinal);
        Assert.DoesNotContain("\"eventType\":\"view\"", wire, StringComparison.Ordinal);
        Assert.DoesNotContain("data: {\"data\":", wire, StringComparison.Ordinal);
    }
}
