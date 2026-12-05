using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Compute;
using DigitalBrain.Kernel;
using DigitalBrain.Modules;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Orleans;
using DigitalBrain.Testing;
using IntoChat.OS.Host.Kernel;
using IntoChat.OS.Host.Primitives;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Agents.Context;
using IntoChat.OS.Modules.AI.Agents.Signals;
using IntoChat.OS.Modules.Flutter;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

using IntoChat.OS.Tests;

namespace IntoChat.OS.Modules.Apps.Tests.Integration.Ino;

public sealed record PumpState
{
    public int Sent { get; init; }
}

[DigitalBrain.Signal("test.presence.worked")]
public sealed record Worked(int Count) : Signal;

public interface IPresenceWorker
{
    Task Work();
}

// A neuron doing its part of a turn: it publishes on the trace the call carries.
[DigitalBrain.Neurons.Neuron(Alias)]
public sealed class PresenceWorker : DigitalBrain.Neurons.Neuron<PumpState>, IPresenceWorker
{
    public const string Alias = "test.presence-worker";

    public Task Work() => Save(State with { Sent = State.Sent + 1 }, new Worked(State.Sent + 1));
}

[DigitalBrain.Modules.Module("test.presence-facts")]
public sealed class PresenceFactsModule : DigitalBrain.Modules.Module
{
    public static ModuleManifest Manifest { get; } = new([], [], [], [], []);
}

// Ino's presence on a real silo: the fold over agent, context, and approval signals.
public sealed class PresenceFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class PresenceFixture : BothRuntimesFixture
    {
        protected override IReadOnlyList<Type> Modules => [.. CatalogFamily.Modules, typeof(AIModule), typeof(FlutterModule), typeof(PresenceFactsModule)];

        protected override void ConfigureSilo(IServiceCollection services)
        {
            services.AddJournalPayloads(typeof(AppsModule).Assembly);
            services.AddJournalPayloads(typeof(ConversationChanged).Assembly);
            services.AddJournalPayloads(typeof(Worked).Assembly);
            services.TryAddSingleton(TimeProvider.System);
            services.OwnedBy();
        }
    }

    private static IPresence Presence(INeuronRuntime runtime) => runtime.Get<IPresence>(IPresence.Key(runtime.Brain.Value));

    private static IConversation ConversationOf(INeuronRuntime runtime, string id = "main")
        => runtime.Get<IConversation>(new NeuronId(runtime.Brain, IConversation.Type, IConversation.KeyOf(ConversationId.Parse(id))));

    private static async Task<IConversation> StartListeningTurn(INeuronRuntime runtime, string conversationId = "main", string text = "hi")
    {
        var conversation = ConversationOf(runtime, conversationId);
        await conversation.Seat("ino", new AgentDefinition
        {
            DisplayName = "Ino",
            Responder = "script.test-presence",
        });
        await conversation.Say(text);
        return conversation;
    }

    private static IAgentContext ContextOf(INeuronRuntime runtime, string name) => runtime.Get<IAgentContext>(new NeuronId(runtime.Brain, "agent-context", "context/" + name));

    private static IFocus FocusTool(INeuronRuntime runtime) => runtime.Get<IFocus>(new NeuronId(runtime.Brain, "ino.focus", IFocus.DefaultKey));

    private static IDisposable As(INeuronRuntime runtime, Who kind)
        => runtime.As(kind, app: "test-app");

    // Makes "main" the current conversation and activates the presence, so its synapses hold before the facts publish.
    private static async Task<INeuronRuntime> Started(PresenceFixture fixture, Action<IServiceCollection>? siloServices = null)
    {
        var runtime = await fixture.Start(NeuronRuntimeKind.Silo, Ct, siloServices: siloServices);
        using var person = runtime.As(Who.Person);
        await runtime.Get<IThreadDirectory>(new NeuronId(runtime.Brain, Threads.Type, IThreadDirectory.DefaultKey)).Open("main");
        await Presence(runtime).Read(Ct);
        return runtime;
    }

    private static async Task<Presence> Eventually(INeuronRuntime runtime, Func<Presence, bool> done)
    {
        var presence = await Presence(runtime).Read(Ct);
        for (var i = 0; i < 200 && !done(presence); i++)
        {
            await Task.Delay(50, Ct);
            presence = await Presence(runtime).Read(Ct);
        }
        Assert.True(done(presence), $"The presence did not reach the expected record; last: {presence}");
        return presence;
    }

    private static string FocusText(string target, string tone, string reason)
        => JsonSerializer.Serialize(new { target, tone, reason, action = new { kind = "open", argument = "files" } });

    [Fact]
    public async Task RunUnder2sWithoutToolIsListening()
    {
        await using var fixture = new PresenceFixture();
        await using var runtime = await Started(fixture);
        using var person = runtime.As(Who.Person);

        var other = await StartListeningTurn(runtime, "other");
        var main = await StartListeningTurn(runtime, "main");
        try
        {
            var presence = await Eventually(runtime, presence => presence.State != PresenceState.Idle);
            Assert.Equal(PresenceState.Listening, presence.State);
        }
        finally
        {
            await other.Stop();
            await main.Stop();
        }
    }

    [Fact]
    public async Task FocusParsedFromUiFocusEntry()
    {
        await using var fixture = new PresenceFixture();
        await using var runtime = await Started(fixture);
        using var person = runtime.As(Who.Person);

        using (As(runtime, Who.App)) { await ContextOf(runtime, "ui.focus").Set(new ContextEntry("ui.focus", FocusText("window:files", "warning", "Look here."), [], [ContextTags.UiFocus])); }

        var presence = await Eventually(runtime, presence => presence.Focus is not null);
        Assert.Equal(new Focus("window:files", FocusTone.Warning, "Look here.", new FocusAction("open", "files")), presence.Focus);
    }

    [Fact]
    public async Task MalformedFocusIsDropped()
    {
        await using var fixture = new PresenceFixture();
        await using var runtime = await Started(fixture);
        using var person = runtime.As(Who.Person);
        var context = ContextOf(runtime, "ui.focus");
        using (As(runtime, Who.App)) { await context.Set(new ContextEntry("ui.focus", FocusText("window:files", "info", "Here."), [], [ContextTags.UiFocus])); }
        await Eventually(runtime, presence => presence.Focus is not null);

        using (As(runtime, Who.App)) { await context.Set(new ContextEntry("ui.focus", "{not json", [], [ContextTags.UiFocus])); }

        await Eventually(runtime, presence => presence.Focus is null);
    }

    [Fact]
    public async Task ModelTrustCannotSetCritical()
    {
        await using var fixture = new PresenceFixture();
        await using var runtime = await Started(fixture);
        using var person = runtime.As(Who.Person);
        var context = ContextOf(runtime, "ui.focus");
        using (As(runtime, Who.App)) { await context.Set(new ContextEntry("ui.focus", FocusText("window:files", "critical", "Platform says."), [], [ContextTags.UiFocus])); }
        Assert.Equal(FocusTone.Critical, (await Eventually(runtime, presence => presence.Focus is not null)).Focus!.Tone);

        using (As(runtime, Who.Agent)) { await context.Set(new ContextEntry("ui.focus", FocusText("window:files", "critical", "Model says."), [], [ContextTags.UiFocus])); }

        await Eventually(runtime, presence => presence.Focus is null);
        var entry = Assert.Single((await context.Read()).Entries);
        Assert.Equal(ContextTrust.Model, entry.Provenance!.Trust);
    }

    [Fact]
    public async Task PointWritesEntryAndNextTurnClears()
    {
        await using var fixture = new PresenceFixture();
        await using var runtime = await Started(fixture);
        using var person = runtime.As(Who.Person);
        var conversation = await StartListeningTurn(runtime, "main", "first");
        await Eventually(runtime, presence => presence.State == PresenceState.Listening);

        var result = await FocusTool(runtime).Point("kind:files.picker", FocusTone.Info, "Pick the report.", new FocusAction("open", "files"));

        Assert.True(result.Ok, result.Text);
        var entry = Assert.Single((await ContextOf(runtime, "ui.focus").Read()).Entries);
        Assert.Equal(IFocus.EntryName, entry.Name);
        Assert.Equal([ContextTags.UiFocus], entry.EffectiveTags);
        using (var json = JsonDocument.Parse(entry.Text))
        {
            Assert.Equal("kind:files.picker", json.RootElement.GetProperty("target").GetString());
            Assert.Equal("files", json.RootElement.GetProperty("action").GetProperty("argument").GetString());
        }
        var focused = await Eventually(runtime, presence => presence.Focus is not null);
        Assert.Equal(new Focus("kind:files.picker", FocusTone.Info, "Pick the report.", new FocusAction("open", "files")), focused.Focus);

        await conversation.Stop();
        await Eventually(runtime, presence => presence.State == PresenceState.Idle);
        await conversation.Say("second");
        try
        {
            await Eventually(runtime, presence => presence.Focus is null);
            Assert.Single((await ContextOf(runtime, "ui.focus").Read()).Entries);
        }
        finally
        {
            await conversation.Stop();
        }
    }

    [Fact]
    public async Task ModelCannotPointCritical()
    {
        await using var fixture = new PresenceFixture();
        await using var runtime = await Started(fixture);
        using var person = runtime.As(Who.Person);

        InoToolResult result;
        using (As(runtime, Who.Agent)) { result = await FocusTool(runtime).Point("window:files", FocusTone.Critical, "Look."); }

        Assert.False(result.Ok);
        Assert.Equal("Critical is reserved for the platform", result.Text);
        Assert.Empty((await ContextOf(runtime, "ui.focus").Read()).Entries);
    }

    [Fact]
    public async Task NeuronKindIsLatestPublisherOnActiveTrace()
    {
        await using var fixture = new PresenceFixture();
        await using var runtime = await Started(fixture);
        using var person = runtime.As(Who.Person);
        var conversation = ConversationOf(runtime, "main");
        await conversation.Seat("ino", new AgentDefinition
        {
            DisplayName = "Ino",
            Responder = "script.test-presence",
        });

        var trace = TraceContext.Begin("person", runtime.Brain.Value, new NeuronId(runtime.Brain, "edge", "request"));
        try
        {
            using (TraceContext.Enter(trace))
            {
                await conversation.Say("hi");
                await Eventually(runtime, presence => presence.TraceId == trace.TraceId);
                await runtime.Get<IPresenceWorker>(new NeuronId(runtime.Brain, PresenceWorker.Alias, "worker")).Work();
            }

            // Trigger PresenceNeuron recomputation outside `trace` so ThreadDirectory's reaction to Stop()
            // is not recorded on `trace` after PresenceWorker.
            await conversation.Stop();
            var presence = await Eventually(runtime, presence => presence.NeuronKind == PresenceWorker.Alias);
            Assert.Equal(trace.TraceId, presence.TraceId);
        }
        finally
        {
            await conversation.Stop();
        }
    }
}
