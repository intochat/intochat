using System.Text.Json;
using DigitalBrain;
using IntoChat.Apps;
using IntoChat.UI;
using IntoChat.UI.Protocol;
using IntoChat.UI.Protocol.Views;
using IntoChat.UI.VibeOs;
using IntoChat.Units;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace IntoChat.ShellApps.Tests.Unit;

public sealed class Wave7VibeOsAndDynamicGateFacts
{
    private const string ValidMarkup = """
        <a2ui title="Focus Timer" permissions="storage.local">
          <column gap="12">
            <heading level="1" subtitle="Pomodoro">Focus Timer</heading>
            <card title="Session" body="25 minutes">
              <stat key="remaining" label="Remaining" value="25:00" />
              <button key="start" label="Start" action="timer.start" tone="accent" />
            </card>
          </column>
        </a2ui>
        """;

    [Fact]
    public void A2UiParser_ParsesExpressDslAndPermissions()
    {
        var doc = A2UiParser.Parse(ValidMarkup);

        Assert.Empty(doc.ParseErrors);
        Assert.Empty(doc.DeadButtonKeys);
        Assert.Equal("Focus Timer", doc.Title);
        Assert.Equal(["storage.local"], doc.DeclaredPermissions);
        var root = Assert.IsType<Column>(doc.View.Root);
        Assert.Contains(root.Children, static n => n is Heading { Value: "Focus Timer" });
        Assert.Contains(root.Children, static n => n is Card { Title: "Session" });
    }

    [Fact]
    public void DynamicScreenGate_FailsClosedOnDeadButtonsUnwiredActionsAndPermissions()
    {
        var deadButtonDoc = A2UiParser.Parse("""<a2ui title="Bad"><button key="noop" label="Dead" /></a2ui>""");
        var deadResult = DynamicScreenGate.Evaluate(deadButtonDoc, new HashSet<string>(["timer.start"]));
        Assert.False(deadResult.Allowed);
        Assert.Contains(deadResult.Violations, static v => v.StartsWith("dead-button:noop", StringComparison.Ordinal));

        var unwiredDoc = A2UiParser.Parse("""<a2ui title="Bad"><button key="go" label="Go" action="unknown.action" /></a2ui>""");
        var unwiredResult = DynamicScreenGate.Evaluate(unwiredDoc, new HashSet<string>(["timer.start"]));
        Assert.False(unwiredResult.Allowed);
        Assert.Contains(unwiredResult.Violations, static v => v.StartsWith("unwired-action:go:unknown.action", StringComparison.Ordinal));

        var restrictedDoc = A2UiParser.Parse("""<a2ui title="Bad" permissions="shell.exec"><text>Hi</text></a2ui>""");
        var restrictedResult = DynamicScreenGate.Evaluate(restrictedDoc, new HashSet<string>(), new HashSet<string>(["shell.exec"]));
        Assert.False(restrictedResult.Allowed);
        Assert.Contains(restrictedResult.Violations, static v => v == "restricted-permission:shell.exec");

        var unconsentedDoc = A2UiParser.Parse(ValidMarkup);
        var unconsentedResult = DynamicScreenGate.Evaluate(unconsentedDoc, new HashSet<string>(["timer.start"]), consentedPermissions: new HashSet<string>());
        Assert.False(unconsentedResult.Allowed);
        Assert.Contains(unconsentedResult.Violations, static v => v == "unconsented-permission:storage.local");
    }

    private sealed class RecordingBrain(BrainId id) : IBrain
    {
        public BrainId Id { get; } = id;

        public Dictionary<string, (long Generation, View View)> PublishedViews { get; } = new(StringComparer.Ordinal);

        public T Get<T>(NeuronId id) where T : class
        {
            if (typeof(T) == typeof(IView))
            {
                return (T)(object)new RecordingView(id.ToString(), PublishedViews);
            }

            throw new NotSupportedException($"Unexpected neuron type {typeof(T).Name}.");
        }

        public ValueTask<IReadOnlyList<ISynapse>> GetSynapsesAsync(CancellationToken ct = default)
            => ValueTask.FromResult<IReadOnlyList<ISynapse>>([]);

        public ValueTask ConnectAsync(ISynapse synapse, CancellationToken ct = default) => ValueTask.CompletedTask;

        public ValueTask DisconnectAsync(SynapseId id, CancellationToken ct = default) => ValueTask.CompletedTask;

        public ValueTask<CauseId> SendAsync(Signal signal, CancellationToken ct = default) => throw new NotSupportedException();

        public ValueTask<CauseId> SendAsync(NeuronId target, Signal signal, CancellationToken ct = default) => throw new NotSupportedException();

        public ValueTask<Impulse<TReply>> AskAsync<TReply>(Signal request, CancellationToken ct = default) where TReply : Signal
            => throw new NotSupportedException();

        public ValueTask<Impulse<TReply>> AskAsync<TReply>(NeuronId target, Signal request, CancellationToken ct = default) where TReply : Signal
            => throw new NotSupportedException();

        public IAsyncEnumerable<Impulse<Signal>> PropagateAsync(Signal signal, CancellationToken ct = default) => throw new NotSupportedException();

        public IAsyncEnumerable<Impulse<Signal>> PropagateAsync(NeuronId target, Signal signal, CancellationToken ct = default) => throw new NotSupportedException();

        public IAsyncEnumerable<Impulse<TSignal>> On<TSignal>(CancellationToken ct = default) where TSignal : Signal => throw new NotSupportedException();

        public IAsyncEnumerable<Impulse<TSignal>> On<TSignal>(NeuronTarget source, CancellationToken ct = default) where TSignal : Signal => throw new NotSupportedException();

        public ValueTask LearnAsync(CauseId cause, Outcome outcome, CancellationToken ct = default) => ValueTask.CompletedTask;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class RecordingView(string address, Dictionary<string, (long Generation, View View)> store) : IView
    {
        public Task Publish(long generation, View view)
        {
            store[address] = (generation, view);
            return Task.CompletedTask;
        }

        public Task<PublishedView?> Read() => Task.FromResult<PublishedView?>(null);
    }
}
