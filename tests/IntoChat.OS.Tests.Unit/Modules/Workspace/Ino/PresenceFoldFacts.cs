using DigitalBrain;
using DigitalBrain.Testing;
using IntoChat.OS.Host.Primitives;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Agents.Context;
using IntoChat.OS.Modules.AI.Agents.Context.Signals;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Identity.Contracts;

namespace IntoChat.OS.Modules.Apps.Tests.Unit.Ino;

public sealed record RecordedPost(string Text, string Id, Visibility Visibility);

public sealed record FakeConversationState(ConversationView? View, RecordedPost[] Posts)
{
    public FakeConversationState() : this(null, []) { }
}

public interface IFakeConversation : IConversation
{
    Task Seed(ConversationView view);
    Task<RecordedPost[]> Posted();
}

[DigitalBrain.Neurons.Neuron(IConversation.Type)]
public sealed class FakeConversation : DigitalBrain.Neurons.Neuron<FakeConversationState>, IFakeConversation
{
    private ConversationId ConvId
        => ConversationId.Parse(Id.Key.StartsWith("conversations/", StringComparison.Ordinal) ? Id.Key["conversations/".Length..] : Id.Key);

    public Task Seed(ConversationView view)
        => Save(State with { View = view }, new ConversationChanged(view.Id, view.Revision));

    public Task<RecordedPost[]> Posted() => Task.FromResult(State.Posts);

    public Task<ConversationView> Read(long? sinceRevision = null)
        => Task.FromResult(State.View ?? new ConversationView(ConvId, 0, [], [], null, [], false, []));

    public Task Configure(ThreadTrustPosture posture, ThreadKind kind, string? title = null, string? leadAgentId = null) => Task.CompletedTask;
    public new Task Seat(string agentId, AgentDefinition definition) => Task.CompletedTask;
    public Task<string?> Say(string text, ModelId? model = null, AttachmentRef[]? attachments = null, string? messageId = null, EntryId? replyTo = null) => throw new NotSupportedException();
    public Task Stop() => Task.CompletedTask;
    public Task<string> Regenerate(EntryId reply) => throw new NotSupportedException();
    public Task Post(string text, string id, Visibility visibility = Visibility.Everyone, string? runId = null)
        => Save(State with { Posts = [.. State.Posts, new RecordedPost(text, id, visibility)] }, new ConversationChanged(ConvId, State.Posts.Length + 1));
    public Task Voiced(string heard, string reply, ModelId model, string id) => Task.CompletedTask;
    public Task Invite(AccountId friend, BrainId? friendBrain = null, DigitalBrain.Components.Role role = DigitalBrain.Components.Role.Editor) => throw new NotSupportedException();
    public Task RemoveMember(AccountId account) => throw new NotSupportedException();
    public Task Pin(string screenType, string screenKey = "default") => Task.CompletedTask;
    public Task<DigitalBrain.Units.PublishedView> Act(string screenType, string screenKey, DigitalBrain.UI.Command command) => throw new NotSupportedException();
    public Task Here() => Task.CompletedTask;
    public Task Leave() => Task.CompletedTask;
    public Task React(EntryId target, string emoji, bool remove = false) => Task.CompletedTask;
    public Task Edit(EntryId target, string text) => Task.CompletedTask;
    public Task Delete(EntryId target) => Task.CompletedTask;
}

public sealed record FakeContextState(ContextEntry[] Entries)
{
    public FakeContextState() : this([]) { }
}

[DigitalBrain.Neurons.Neuron("agent-context")]
public sealed class FakeAgentContext : DigitalBrain.Neurons.Neuron<FakeContextState>, IAgentContext
{
    public Task Set(ContextEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var kept = entry with { Provenance = entry.Provenance ?? new EntryProvenance("", DateTimeOffset.UtcNow, ContextTrust.App) };
        var entries = State.Entries.Where(item => item.Name != entry.Name).Append(kept).ToArray();
        return Save(State with { Entries = entries }, new ContextUpdated(Id.ToString(), entries.Length, entry.Name));
    }

    public Task Remove(string name) => Save(State with { Entries = [.. State.Entries.Where(item => item.Name != name)] }, new ContextRemoved(Id.ToString(), 0, name));

    public Task<ContextSnapshot> Read() => Task.FromResult(new ContextSnapshot(0, State.Entries));

    public async Task<bool> Upsert(ContextEntry entry) { await Set(entry); return true; }

    public async Task<bool> Withdraw(string name) { await Remove(name); return true; }
}

public sealed class PresenceFoldFacts
{
    private static readonly BrainId Brain = new("local");
    private const string ConvId = "main";
    private static readonly NeuronId PresenceId = IPresence.Key(Brain.Value);

    private static async Task<TestOS> Started()
    {
        var os = TestOS.Local();
        os.Register<PresenceNeuron>()
            .Register<ThreadDirectoryNeuron>()
            .Register<IntoChat.OS.Modules.Apps.Approvals.ApprovalsNeuron>()
            .Register<FakeConversation>()
            .Register<FakeAgentContext>();
        await os.Get<IThreadDirectory>(new NeuronId(Brain, Threads.Type, IThreadDirectory.DefaultKey)).Open(ConvId);
        return os;
    }

    private static IFakeConversation ConversationOf(TestOS os)
        => os.Get<IFakeConversation>(new NeuronId(Brain, IConversation.Type, IConversation.KeyOf(ConversationId.Parse(ConvId))));

    private static IPresence Presence(TestOS os) => os.Get<IPresence>(PresenceId);

    private static async Task<Presence> Settled(TestOS os)
    {
        await os.Idle();
        return await Presence(os).Read(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task ReactivationRebuildsPresenceFromConversationAndContexts()
    {
        using var person = IntoChat.OS.Tests.TestEdge.Authority.Enter(IntoChat.OS.Tests.TestEdge.Authority.Person("local", "local", Brain));
        await using var os = await Started();
        var run = new AgentRun("run-1", AgentRunStatus.Running, "hi", os.Clock.GetUtcNow())
        {
            ToolCalls = [new AgentToolCall("c1", "files_write", """{"name":"a.txt"}""")],
        };
        await ConversationOf(os).Seed(new ConversationView(
            ConversationId.Parse(ConvId), 1, [], [], run, [], false, ["context/security.posture"]));
        await os.Get<IAgentContext>(new NeuronId(Brain, "agent-context", "context/security.posture"))
            .Set(new ContextEntry("stop", "Stop now.", [], [ContextTags.Interrupt], new EntryProvenance("person", DateTimeOffset.UtcNow, ContextTrust.User)));

        var paused = await Settled(os);

        Assert.Equal(PresenceState.Paused, paused.State);
        Assert.Equal("Stop now.", paused.Reason);

        await os.Deactivate(PresenceId);
        await os.Idle();
        await os.Get<IAgentContext>(new NeuronId(Brain, "agent-context", "context/security.posture")).Remove("stop");
        await os.Idle();
        await os.Deactivate(PresenceId);
        await os.Idle();

        var working = await Settled(os);
        Assert.Equal(PresenceState.Working, working.State);
        Assert.Equal("files_write", working.Reason);
    }

    [Fact]
    public async Task ListeningExpiresAfterTwoSeconds()
    {
        using var person = IntoChat.OS.Tests.TestEdge.Authority.Enter(IntoChat.OS.Tests.TestEdge.Authority.Person("local", "local", Brain));
        await using var os = await Started();
        await Settled(os);

        var run = new AgentRun("run-1", AgentRunStatus.Running, "hi", os.Clock.GetUtcNow());
        await ConversationOf(os).Seed(new ConversationView(ConversationId.Parse(ConvId), 1, [], [], run, [], false, []));
        Assert.Equal(PresenceState.Listening, (await Settled(os)).State);

        os.Clock.Advance(TimeSpan.FromSeconds(2.1));

        Assert.Equal(PresenceState.Idle, (await Settled(os)).State);
    }
}
