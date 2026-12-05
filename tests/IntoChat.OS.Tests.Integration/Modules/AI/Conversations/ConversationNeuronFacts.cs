using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Connections.Integrations;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Http.Surface;
using DigitalBrain.Runtime.Orleans;
using DigitalBrain.Runtime.Orleans.Capabilities;
using DigitalBrain.Runtime.Orleans.Signalling;
using DigitalBrain.Testing;
using IntoChat.OS.Host.Kernel;
using IntoChat.OS.Host.Primitives;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Agents.Context;
using IntoChat.OS.Modules.AI.Agents.Signals;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Identity.Contracts;
using IntoChat.OS.Tests;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.AI.Tests.Integration.Conversations;

public sealed class ConversationNeuronFacts(AiFixture fixture) : IClassFixture<AiFixture>
{
    private static readonly TimeSpan Within = TimeSpan.FromSeconds(20);

    [Fact]
    public async Task SayAppendsBothSidesAndClosesTheRun()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var runtime = await Start(StubChatClient.Replying("ok"), ct);
        using var person = runtime.As(Who.Person);
        var convId = ConversationId.New();
        var id = runtime.Id(IConversation.Type, IConversation.KeyOf(convId));
        var conversation = runtime.Get<IConversation>(id);

        await conversation.Seat("ino", new AgentDefinition { Instructions = "x" });
        await conversation.Say("hello");
        var view = await WaitUntilIdle(conversation, minRuns: 1, ct);

        await runtime.WaitForSignals<ConversationChanged>(id, 3, Within, ct);
        Assert.Equal(["hello", "ok"], view.Entries.OfType<Said>().Select(s => s.Text));
        Assert.Null(view.Active);
        Assert.Equal(AgentRunStatus.Completed, Assert.Single(view.Runs).Status);
    }

    // R1 + R2 + R3 + R4: Responder seat parks run with zero model calls, publishes ReplyRequested, refuses wrong callers,
    // settles through Post(..., runId) idempotently, and model-backed seats never publish ReplyRequested.
    [Fact]
    public async Task ResponderSeatParksWithoutModelCallAndSettlesThroughAuthorizedPost()
    {
        var ct = TestContext.Current.CancellationToken;
        var modelCalls = 0;
        var client = new StubChatClient((_, _, _) =>
        {
            Interlocked.Increment(ref modelCalls);
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "model reply")));
        });

        await using var runtime = await Start(client, ct);
        var convId = ConversationId.New();
        var id = runtime.Id(IConversation.Type, IConversation.KeyOf(convId));
        var conversation = runtime.Get<IConversation>(id);

        // R2: Model-backed seat does not publish ReplyRequested.
        using (runtime.As(Who.Person))
        {
            await conversation.Seat("ino", new AgentDefinition { DisplayName = "Ino", Instructions = "x" });
            await conversation.Say("normal question");
            await WaitUntilIdle(conversation, minRuns: 1, ct);
        }
        Assert.Equal(1, Volatile.Read(ref modelCalls));
        Assert.Empty(await runtime.Signals<ReplyRequested>(id, ct));

        // R1: Responder seat parks run with zero model calls and publishes ReplyRequested.
        string? runId;
        using (runtime.As(Who.Person))
        {
            await conversation.Seat("scrum-master", new AgentDefinition
            {
                DisplayName = "Scrum Master",
                Handle = "@scrum",
                Responder = "script.scrum-master",
            });
            runId = await conversation.Say("Hey @scrum what is blocking ENG-2?");
            Assert.False(string.IsNullOrWhiteSpace(runId));
        }

        var requested = await runtime.WaitForSignals<ReplyRequested>(id, 1, Within, ct);
        var req = Assert.Single(requested);
        Assert.Equal(convId, req.Id);
        Assert.Equal(EntryIds.Said(runId!), req.Entry);
        Assert.Equal("Hey @scrum what is blocking ENG-2?", req.Text);
        Assert.Equal(runId, req.RunId);
        Assert.Equal("scrum-master", req.AgentId);
        Assert.Equal(1, Volatile.Read(ref modelCalls)); // Still zero model calls for responder seat.

        // R3: Wrong caller (different script or person) is refused with UnauthorizedAccessException.
        using (runtime.As(Who.App, app: "script.impostor"))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                conversation.Post("spoofed", $"reply-{runId}", runId: runId));
        }
        using (runtime.As(Who.Person))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                conversation.Post("person spoof", $"reply-{runId}", runId: runId));
        }

        // Authorized responder settles the run cleanly.
        using (runtime.As(Who.App, app: "script.scrum-master"))
        {
            await conversation.Post("ENG-1 is blocking ENG-2.", $"reply-{runId}", runId: runId);
            // R4: Duplicate/late Post with same runId is a no-op.
            await conversation.Post("duplicate reply", $"reply-dup-{runId}", runId: runId);
        }

        using (runtime.As(Who.Person))
        {
            var view = await WaitUntilIdle(conversation, minRuns: 2, ct);
            var scrumReplies = view.Entries.OfType<Said>().Where(s => s.Sender?.AccountId == "scrum-master").ToArray();
            var reply = Assert.Single(scrumReplies);
            Assert.Equal("ENG-1 is blocking ENG-2.", reply.Text);
            Assert.Equal(AgentRunStatus.Completed, view.Runs[^1].Status);
        }
    }

    // R5: Unanswered responder seat times out and closes the run as Failed with a notice line.
    [Fact]
    public async Task ResponderSeatTimeoutClosesRunAsFailedWithNotice()
    {
        var ct = TestContext.Current.CancellationToken;
        var client = new StubChatClient((_, _, _) => throw new InvalidOperationException("Model must not be called for responder seat."));

        await using var runtime = await Start(client, ct);
        using var person = runtime.As(Who.Person);
        var convId = ConversationId.New();
        var id = runtime.Id(IConversation.Type, IConversation.KeyOf(convId));
        var conversation = runtime.Get<IConversation>(id);

        await conversation.Seat("slow-bot", new AgentDefinition
        {
            DisplayName = "Slow Bot",
            Responder = "script.slow-bot",
            Timeout = TimeSpan.FromMilliseconds(300),
        });

        await conversation.Say("are you there?");
        var view = await WaitUntilIdle(conversation, minRuns: 1, ct);

        var run = Assert.Single(view.Runs);
        Assert.Equal(AgentRunStatus.Failed, run.Status);
        Assert.Equal(AgentFailure.TimedOut, run.Failure);
        var notice = Assert.Single(view.Entries.OfType<Said>(), s => s.By is Participant.Assistant);
        Assert.Contains("did not reply in time", notice.Text, StringComparison.OrdinalIgnoreCase);
    }

    // R6: Only a person in person may seat a responder (scripts and agents are refused).
    [Fact]
    public async Task SeatingAResponderRefusesNonPersonCallers()
    {
        var ct = TestContext.Current.CancellationToken;
        var client = new StubChatClient((_, _, _) => Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "ok"))));

        await using var runtime = await Start(client, ct);
        var convId = ConversationId.New();
        var id = runtime.Id(IConversation.Type, IConversation.KeyOf(convId));
        var conversation = runtime.Get<IConversation>(id);

        using (runtime.As(Who.App, app: "script.rogue"))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                conversation.Seat("rogue", new AgentDefinition { DisplayName = "Rogue", Responder = "script.rogue" }));
        }

        using (runtime.As(Who.Agent))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                conversation.Seat("rogue", new AgentDefinition { DisplayName = "Rogue", Responder = "script.rogue" }));
        }
    }

    // R7: Hand-off from a model-backed seat to a responder seat is refused.
    [Fact]
    public async Task HandoffToAResponderSeatIsRefused()
    {
        var ct = TestContext.Current.CancellationToken;
        var client = new StubChatClient((_, _, _) =>
            Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "Passing this to @scrum."))));

        await using var runtime = await Start(client, ct);
        using var person = runtime.As(Who.Person);
        var convId = ConversationId.New();
        var id = runtime.Id(IConversation.Type, IConversation.KeyOf(convId));
        var conversation = runtime.Get<IConversation>(id);

        await conversation.Seat("ino", new AgentDefinition { DisplayName = "Ino", Instructions = "x" });
        await conversation.Seat("scrum-master", new AgentDefinition
        {
            DisplayName = "Scrum Master",
            Handle = "@scrum",
            Responder = "script.scrum-master",
        });

        await conversation.Say("hello ino");
        var view = await WaitUntilIdle(conversation, minRuns: 1, ct);

        Assert.Single(view.Runs);
        Assert.Empty(await runtime.Signals<ReplyRequested>(id, ct));
    }

    // R8: Shared room publishes ReplyRequested only when a responder seat is @mentioned, never on normal messages.
    [Fact]
    public async Task SharedRoomPublishesReplyRequestedOnlyWhenResponderSeatIsMentioned()
    {
        var ct = TestContext.Current.CancellationToken;
        var client = new StubChatClient((_, _, _) => Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "room model reply"))));

        await using var runtime = await Start(client, ct);
        var convId = ConversationId.New();
        var id = runtime.Id(IConversation.Type, IConversation.KeyOf(convId));
        var conversation = runtime.Get<IConversation>(id);

        using (runtime.As(Who.Person))
        {
            await conversation.Configure(ThreadTrustPosture.CrossBrainShared, ThreadKind.SharedRoom, "Sprint Room");
            await conversation.Seat("scrum-master", new AgentDefinition
            {
                DisplayName = "Scrum Master",
                Handle = "@scrum",
                Responder = "script.scrum-master",
            });

            // Normal message without @mention triggers no ReplyRequested.
            await conversation.Say("just chatting with teammates");
        }
        Assert.Empty(await runtime.Signals<ReplyRequested>(id, ct));

        // Explicit @scrum mention publishes ReplyRequested and parks the room run for script.scrum-master.
        using (runtime.As(Who.Person))
        {
            await conversation.Say("Hey @scrum what is blocked?");
        }

        var requested = await runtime.WaitForSignals<ReplyRequested>(id, 1, Within, ct);
        var req = Assert.Single(requested);
        Assert.Equal("scrum-master", req.AgentId);

        using (runtime.As(Who.App, app: "script.scrum-master"))
        {
            await conversation.Post("Nothing is blocked.", $"room-{req.RunId}", runId: req.RunId);
        }

        using (runtime.As(Who.Person))
        {
            var view = await WaitUntilIdle(conversation, minRuns: 1, ct);
            Assert.Contains(view.Entries.OfType<Said>(), s => s.Sender?.AccountId == "scrum-master" && s.Text == "Nothing is blocked.");
        }
    }

    [Fact]
    public async Task ToolStepsAreLoggedAndPaired()
    {
        var ct = TestContext.Current.CancellationToken;
        var callStep = 0;
        var brainName = string.Empty;
        var client = new StubChatClient((messages, options, _) =>
        {
            if (callStep++ == 0)
            {
                var call = new FunctionCallContent("c-1", "agent_context_read", new Dictionary<string, object?> { ["key"] = $"{brainName}/context/test" });
                return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, [call])));
            }
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "done with tool")));
        });

        await using var runtime = await Start(client, ct, wireSurface: true);
        brainName = runtime.Brain.Value;
        using var person = runtime.As(Who.Person);
        var convId = ConversationId.New();
        var id = runtime.Id(IConversation.Type, IConversation.KeyOf(convId));
        var conversation = runtime.Get<IConversation>(id);

        await conversation.Seat("ino", new AgentDefinition
        {
            Instructions = "use tools",
            Contracts = [typeof(IAgentContext).FullName!],
        });
        await conversation.Say("read context");
        var view = await WaitUntilIdle(conversation, minRuns: 1, ct);

        var called = Assert.Single(view.Entries.OfType<Called>());
        var returned = Assert.Single(view.Entries.OfType<Returned>());
        Assert.Equal("c-1", EntryIds.CallOf(called.Id));
        Assert.Equal(EntryIds.CallOf(called.Id), EntryIds.CallOf(returned.Id));
        Assert.Equal(called.Tool, returned.Tool);
    }

    [Fact]
    public async Task ASecretSplitAcrossChunksIsNeverStored()
    {
        var ct = TestContext.Current.CancellationToken;
        var firstChunkSent = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseRest = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        async IAsyncEnumerable<ChatResponseUpdate> Stream(
            IReadOnlyList<ChatMessage> _,
            ChatOptions? __,
            [EnumeratorCancellation] CancellationToken token)
        {
            yield return new ChatResponseUpdate(ChatRole.Assistant, "key sk_");
            firstChunkSent.TrySetResult();
            await releaseRest.Task.WaitAsync(token);
            yield return new ChatResponseUpdate(ChatRole.Assistant, "live_x9");
            yield return new ChatResponseUpdate(ChatRole.Assistant, ".");
        }

        await using var runtime = await Start(StubChatClient.StreamingOnly(Stream), ct, secret: "sk_live_x9");
        using var person = runtime.As(Who.Person);
        var convId = ConversationId.New();
        var id = runtime.Id(IConversation.Type, IConversation.KeyOf(convId));
        var conversation = runtime.Get<IConversation>(id);

        await conversation.Seat("ino", new AgentDefinition { Instructions = "x" });
        await conversation.Say("reveal");
        await firstChunkSent.Task.WaitAsync(Within, ct);

        var mid = await conversation.Read();
        Assert.DoesNotContain("sk_live", mid.Active?.Reply ?? string.Empty, StringComparison.Ordinal);

        releaseRest.TrySetResult();
        var view = await WaitUntilIdle(conversation, minRuns: 1, ct);

        var allText = AllText(view);
        Assert.DoesNotContain(allText, t => t.Contains("sk_live", StringComparison.Ordinal));
        Assert.Contains(view.Entries.OfType<Said>(), s => s.Text == "key ****.");
    }

    [Fact]
    public async Task StopKeepsThePartialTextAsACancelledRun()
    {
        var ct = TestContext.Current.CancellationToken;
        var partialSent = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        async IAsyncEnumerable<ChatResponseUpdate> Stream(
            IReadOnlyList<ChatMessage> _,
            ChatOptions? __,
            [EnumeratorCancellation] CancellationToken token)
        {
            yield return new ChatResponseUpdate(ChatRole.Assistant, "partial words");
            partialSent.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
        }

        await using var runtime = await Start(StubChatClient.StreamingOnly(Stream), ct);
        using var person = runtime.As(Who.Person);
        var convId = ConversationId.New();
        var id = runtime.Id(IConversation.Type, IConversation.KeyOf(convId));
        var conversation = runtime.Get<IConversation>(id);

        await conversation.Seat("ino", new AgentDefinition { Instructions = "x" });
        await conversation.Say("long answer");
        await partialSent.Task.WaitAsync(Within, ct);

        // Wait until partial text is stored in ActiveRun before stopping.
        await WaitUntil(async () => (await conversation.Read()).Active?.Reply == "partial words", ct);
        await conversation.Stop();

        var view = await WaitUntilIdle(conversation, minRuns: 1, ct);
        var run = Assert.Single(view.Runs);
        Assert.Equal(AgentRunStatus.Cancelled, run.Status);
        Assert.Equal("partial words", run.Reply);
    }

    [Fact]
    public async Task RegenerateReplacesTheLatestReply()
    {
        var ct = TestContext.Current.CancellationToken;
        var turn = 0;
        var client = new StubChatClient((_, _, _) =>
            Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, ++turn == 1 ? "first" : "second"))));

        await using var runtime = await Start(client, ct);
        using var person = runtime.As(Who.Person);
        var convId = ConversationId.New();
        var id = runtime.Id(IConversation.Type, IConversation.KeyOf(convId));
        var conversation = runtime.Get<IConversation>(id);

        await conversation.Seat("ino", new AgentDefinition { Instructions = "x" });
        await conversation.Say("hello");
        var first = await WaitUntilIdle(conversation, minRuns: 1, ct);
        var firstRunId = Assert.Single(first.Runs).RunId;

        await conversation.Regenerate(EntryIds.Reply(firstRunId));
        var second = await WaitUntilIdle(conversation, minRuns: 2, ct);

        var said = second.Entries.OfType<Said>().Last();
        Assert.Equal("second", said.Text);
        Assert.Equal(EntryIds.Reply(firstRunId), said.Replaces);
        await Assert.ThrowsAsync<InvalidOperationException>(() => conversation.Regenerate(EntryIds.Reply(firstRunId)));
    }

    [Fact]
    public async Task RegenerateRetriesAFailedRun()
    {
        var ct = TestContext.Current.CancellationToken;
        var turn = 0;
        var client = new StubChatClient((_, _, _) =>
        {
            if (++turn == 1)
            {
                throw new InvalidOperationException("temporary failure");
            }
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "recovered")));
        });

        await using var runtime = await Start(client, ct);
        using var person = runtime.As(Who.Person);
        var convId = ConversationId.New();
        var id = runtime.Id(IConversation.Type, IConversation.KeyOf(convId));
        var conversation = runtime.Get<IConversation>(id);

        await conversation.Seat("ino", new AgentDefinition { Instructions = "x" });
        await conversation.Say("try again");
        var failed = await WaitUntilIdle(conversation, minRuns: 1, ct);
        var failedRun = Assert.Single(failed.Runs);
        Assert.Equal(AgentRunStatus.Failed, failedRun.Status);

        await conversation.Regenerate(EntryIds.Reply(failedRun.RunId));
        var retried = await WaitUntilIdle(conversation, minRuns: 2, ct);
        var reply = retried.Entries.OfType<Said>().Last();
        Assert.Equal("recovered", reply.Text);
        Assert.Equal(EntryIds.Reply(failedRun.RunId), reply.Replaces);
    }

    [Fact]
    public async Task ReadSinceReturnsOnlyNewEntries()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var runtime = await Start(StubChatClient.Replying("ok"), ct);
        using var person = runtime.As(Who.Person);
        var convId = ConversationId.New();
        var id = runtime.Id(IConversation.Type, IConversation.KeyOf(convId));
        var conversation = runtime.Get<IConversation>(id);

        await conversation.Seat("ino", new AgentDefinition { Instructions = "x" });
        await conversation.Say("one");
        var before = await WaitUntilIdle(conversation, minRuns: 1, ct);

        await conversation.Say("two");
        await WaitUntilIdle(conversation, minRuns: 2, ct);

        var delta = await conversation.Read(before.Revision);
        Assert.NotEmpty(delta.Entries);
        Assert.All(delta.Entries, e => Assert.DoesNotContain(e.Id, before.Entries.Select(x => x.Id)));
    }

    [Fact]
    public async Task AnotherBrainCannotReadOrSay()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var runtime = await Start(StubChatClient.Replying("ok"), ct);
        var convId = ConversationId.New();
        var id = runtime.Id(IConversation.Type, IConversation.KeyOf(convId));
        var conversation = runtime.Get<IConversation>(id);

        using (runtime.As(Who.Person))
        {
            await conversation.Seat("ino", new AgentDefinition { Instructions = "x" });
        }

        using var other = runtime.Edge.Enter(runtime.Edge.Person("other-person", "other-account", new BrainId("another-brain")));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => conversation.Read());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => conversation.Say("hi"));
    }

    [Fact]
    public async Task AnInterruptBlocksAndItsRemovalUnblocks()
    {
        var ct = TestContext.Current.CancellationToken;
        // The person raises and clears the posture interrupt, which only the brain's owner may.
        await using var runtime = await Start(StubChatClient.Replying("ok"), ct, ownedByThePerson: true);
        using var person = runtime.As(Who.Person);
        var convId = ConversationId.New();
        var id = runtime.Id(IConversation.Type, IConversation.KeyOf(convId));
        var conversation = runtime.Get<IConversation>(id);
        var posture = runtime.Get<IAgentContext>(runtime.Id("agent-context", "context/security.posture"));

        await conversation.Seat("ino", new AgentDefinition { Instructions = "x", Contexts = ["context/security.posture"] });
        await posture.Set(new ContextEntry("halt", "policy hold", [], [ContextTags.Interrupt]));

        await WaitUntil(async () => (await conversation.Read()).Blocked, ct);
        var blockedErr = await Assert.ThrowsAsync<InvalidOperationException>(() => conversation.Say("blocked turn"));
        Assert.StartsWith("Blocked: ", blockedErr.Message, StringComparison.Ordinal);

        await posture.Remove("halt");
        await WaitUntil(async () => !(await conversation.Read()).Blocked, ct);
        await conversation.Say("unblocked turn");
        var view = await WaitUntilIdle(conversation, minRuns: 1, ct);
        Assert.Equal(["unblocked turn", "ok"], view.Entries.OfType<Said>().Select(s => s.Text));
    }

    [Fact]
    public async Task PostIsRecordedOncePerId()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var runtime = await Start(StubChatClient.Replying("ok"), ct);
        using var person = runtime.As(Who.Person);
        var convId = ConversationId.New();
        var conversation = runtime.Get<IConversation>(runtime.Id(IConversation.Type, IConversation.KeyOf(convId)));

        await conversation.Seat("ino", new AgentDefinition { Instructions = "x" });
        await conversation.Post("Welcome!", "greeting");
        await conversation.Post("Welcome!", "greeting");

        var view = await conversation.Read();
        var post = Assert.Single(view.Entries.OfType<Said>());
        Assert.Equal(EntryIds.Post("greeting"), post.Id);
        Assert.Equal("Welcome!", post.Text);
    }

    [Fact]
    public async Task EveryChunkBecomesADeltaInOrder()
    {
        var ct = TestContext.Current.CancellationToken;
        static async IAsyncEnumerable<ChatResponseUpdate> Stream(
            IReadOnlyList<ChatMessage> _,
            ChatOptions? __,
            [EnumeratorCancellation] CancellationToken token)
        {
            for (var i = 0; i < 200; i++)
            {
                token.ThrowIfCancellationRequested();
                yield return new ChatResponseUpdate(ChatRole.Assistant, $"w{i} ");
            }
            await Task.CompletedTask;
        }

        await using var runtime = await Start(StubChatClient.StreamingOnly(Stream), ct);
        using var person = runtime.As(Who.Person);
        var convId = ConversationId.New();
        var id = runtime.Id(IConversation.Type, IConversation.KeyOf(convId));
        var conversation = runtime.Get<IConversation>(id);

        var deltas = new List<TextDelta>();
        await using var listen = await runtime.Services.GetRequiredService<IClusterListeners>()
            .Listen<TextDelta>("test-deltas", (pub, delta, _) =>
            {
                if (pub == id) { lock (deltas) { deltas.Add(delta); } }
                return Task.CompletedTask;
            });

        await conversation.Seat("ino", new AgentDefinition { Instructions = "x" });
        await conversation.Say("stream 200");
        var view = await WaitUntilIdle(conversation, minRuns: 1, ct);

        var runId = Assert.Single(view.Runs).RunId;
        var finalReply = view.Entries.OfType<Said>().Last(e => e.By is Participant.Assistant);
        await WaitUntil(() => { lock (deltas) { return Task.FromResult(deltas.Count >= 200); } }, ct);
        TextDelta[] snapshot;
        lock (deltas) { snapshot = [.. deltas]; }

        Assert.Equal(200, snapshot.Length);
        Assert.Equal(finalReply.Text, string.Concat(snapshot.Select(d => d.Delta)));
        Assert.Equal(snapshot.Select(d => d.At), snapshot.Select((_, i) => snapshot.Take(i).Sum(x => x.Delta.Length)));
        Assert.All(snapshot, d => Assert.Equal(EntryIds.Reply(runId), d.Entry));
    }

    [Fact]
    public async Task TextOnlyProgressPublishesNoConversationChanged()
    {
        var ct = TestContext.Current.CancellationToken;
        static async IAsyncEnumerable<ChatResponseUpdate> Stream(
            IReadOnlyList<ChatMessage> _,
            ChatOptions? __,
            [EnumeratorCancellation] CancellationToken token)
        {
            for (var i = 0; i < 50; i++)
            {
                token.ThrowIfCancellationRequested();
                yield return new ChatResponseUpdate(ChatRole.Assistant, $"w{i} ");
                if (i == 25) { await Task.Delay(TimeSpan.FromMilliseconds(350), token); }
            }
        }

        await using var runtime = await Start(StubChatClient.StreamingOnly(Stream), ct);
        using var person = runtime.As(Who.Person);
        var convId = ConversationId.New();
        var id = runtime.Id(IConversation.Type, IConversation.KeyOf(convId));
        var conversation = runtime.Get<IConversation>(id);

        await conversation.Seat("ino", new AgentDefinition { Instructions = "x" });
        var before = (await conversation.Read()).Revision;

        await conversation.Say("stream");
        await WaitUntilIdle(conversation, minRuns: 1, ct);

        var changed = await runtime.Signals<ConversationChanged>(id, ct);
        Assert.Equal(2, changed.Count(c => c.Revision > before));
    }

    [Fact]
    public async Task ProgressIsStillStoredWhileStreaming()
    {
        var ct = TestContext.Current.CancellationToken;
        var sentThree = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        async IAsyncEnumerable<ChatResponseUpdate> Stream(
            IReadOnlyList<ChatMessage> _,
            ChatOptions? __,
            [EnumeratorCancellation] CancellationToken token)
        {
            yield return new ChatResponseUpdate(ChatRole.Assistant, "w0 ");
            yield return new ChatResponseUpdate(ChatRole.Assistant, "w1 ");
            yield return new ChatResponseUpdate(ChatRole.Assistant, "w2 ");
            sentThree.TrySetResult();
            await release.Task.WaitAsync(token);
            yield return new ChatResponseUpdate(ChatRole.Assistant, "done");
        }

        await using var runtime = await Start(StubChatClient.StreamingOnly(Stream), ct);
        using var person = runtime.As(Who.Person);
        var convId = ConversationId.New();
        var id = runtime.Id(IConversation.Type, IConversation.KeyOf(convId));
        var conversation = runtime.Get<IConversation>(id);

        await conversation.Seat("ino", new AgentDefinition { Instructions = "x" });
        await conversation.Say("hold");
        await sentThree.Task.WaitAsync(Within, ct);

        await WaitUntil(async () => (await conversation.Read()).Active?.Reply == "w0 w1 w2 ", ct);
        Assert.Equal("w0 w1 w2 ", (await conversation.Read()).Active!.Reply);

        release.TrySetResult();
        await WaitUntilIdle(conversation, minRuns: 1, ct);
    }

    [Fact]
    public async Task DeltasHoldBackASecretTail()
    {
        var ct = TestContext.Current.CancellationToken;
        static async IAsyncEnumerable<ChatResponseUpdate> Stream(
            IReadOnlyList<ChatMessage> _,
            ChatOptions? __,
            [EnumeratorCancellation] CancellationToken token)
        {
            yield return new ChatResponseUpdate(ChatRole.Assistant, "key sk_");
            yield return new ChatResponseUpdate(ChatRole.Assistant, "live_x9");
            yield return new ChatResponseUpdate(ChatRole.Assistant, ".");
            await Task.CompletedTask;
        }

        await using var runtime = await Start(StubChatClient.StreamingOnly(Stream), ct, secret: "sk_live_x9");
        using var person = runtime.As(Who.Person);
        var convId = ConversationId.New();
        var id = runtime.Id(IConversation.Type, IConversation.KeyOf(convId));
        var conversation = runtime.Get<IConversation>(id);

        var deltas = new List<TextDelta>();
        await using var listen = await runtime.Services.GetRequiredService<IClusterListeners>()
            .Listen<TextDelta>("test-secret-deltas", (pub, delta, _) =>
            {
                if (pub == id) { lock (deltas) { deltas.Add(delta); } }
                return Task.CompletedTask;
            });

        await conversation.Seat("ino", new AgentDefinition { Instructions = "x" });
        await conversation.Say("reveal");
        await WaitUntilIdle(conversation, minRuns: 1, ct);
        // Deltas are ephemeral and reach the listener on their own path, possibly after the run is idle: wait for the last one.
        await WaitUntil(() => Task.FromResult(Text(deltas).EndsWith('.')), ct);

        TextDelta[] snapshot;
        lock (deltas) { snapshot = [.. deltas]; }

        Assert.DoesNotContain(snapshot, d => d.Delta.Contains("sk_", StringComparison.Ordinal));
        Assert.Equal("key ****.", string.Concat(snapshot.Select(d => d.Delta)));
    }

    [Fact]
    public async Task DeltasHoldBackASecretSplitMidStream()
    {
        var ct = TestContext.Current.CancellationToken;
        static async IAsyncEnumerable<ChatResponseUpdate> Stream(
            IReadOnlyList<ChatMessage> _,
            ChatOptions? __,
            [EnumeratorCancellation] CancellationToken token)
        {
            yield return new ChatResponseUpdate(ChatRole.Assistant, "prefix text is long key sk_");
            yield return new ChatResponseUpdate(ChatRole.Assistant, "live_x9");
            yield return new ChatResponseUpdate(ChatRole.Assistant, " and lots of trailing text.");
            await Task.CompletedTask;
        }

        await using var runtime = await Start(StubChatClient.StreamingOnly(Stream), ct, secret: "sk_live_x9");
        using var person = runtime.As(Who.Person);
        var convId = ConversationId.New();
        var id = runtime.Id(IConversation.Type, IConversation.KeyOf(convId));
        var conversation = runtime.Get<IConversation>(id);

        var deltas = new List<TextDelta>();
        await using var listen = await runtime.Services.GetRequiredService<IClusterListeners>()
            .Listen<TextDelta>("test-midstream-secret-deltas", (pub, delta, _) =>
            {
                if (pub == id) { lock (deltas) { deltas.Add(delta); } }
                return Task.CompletedTask;
            });

        await conversation.Seat("ino", new AgentDefinition { Instructions = "x" });
        await conversation.Say("reveal midstream");
        var view = await WaitUntilIdle(conversation, minRuns: 1, ct);
        await WaitUntil(() => Task.FromResult(Text(deltas).EndsWith("text.", StringComparison.Ordinal)), ct);

        TextDelta[] snapshot;
        lock (deltas) { snapshot = [.. deltas]; }

        Assert.True(snapshot.Length > 1);
        Assert.DoesNotContain(snapshot, d => d.Delta.Contains("sk", StringComparison.Ordinal));
        Assert.DoesNotContain(snapshot, d => d.Delta.Contains("live_x9", StringComparison.Ordinal));
        Assert.Equal(
            "prefix text is long key **** and lots of trailing text.",
            string.Concat(snapshot.Select(d => d.Delta)));
        Assert.Equal(snapshot.Select(d => d.At), snapshot.Select((_, i) => snapshot.Take(i).Sum(x => x.Delta.Length)));
        Assert.Equal("prefix text is long key **** and lots of trailing text.", view.Entries.OfType<Said>().Last().Text);
    }

    [Fact]
    public async Task TextDeltaIsNeverJournaled()
    {
        var ct = TestContext.Current.CancellationToken;
        static async IAsyncEnumerable<ChatResponseUpdate> Stream(
            IReadOnlyList<ChatMessage> _,
            ChatOptions? __,
            [EnumeratorCancellation] CancellationToken token)
        {
            yield return new ChatResponseUpdate(ChatRole.Assistant, "hello ");
            yield return new ChatResponseUpdate(ChatRole.Assistant, "world");
            await Task.CompletedTask;
        }

        await using var runtime = await Start(StubChatClient.StreamingOnly(Stream), ct);
        using var person = runtime.As(Who.Person);
        var convId = ConversationId.New();
        var id = runtime.Id(IConversation.Type, IConversation.KeyOf(convId));
        var conversation = runtime.Get<IConversation>(id);

        await conversation.Seat("ino", new AgentDefinition { Instructions = "x" });
        await conversation.Say("ephemeral check");
        await WaitUntilIdle(conversation, minRuns: 1, ct);

        var journal = runtime.Services.GetRequiredService<IBrainJournalWriter>();
        Assert.Null(await SignalLog.Newest(journal, id, "conversation.text-delta", ct));
    }

    [Fact]
    public async Task StopCancelsTheProviderStream()
    {
        var ct = TestContext.Current.CancellationToken;
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var observed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        async IAsyncEnumerable<ChatResponseUpdate> Stream(
            IReadOnlyList<ChatMessage> _,
            ChatOptions? __,
            [EnumeratorCancellation] CancellationToken token)
        {
            using var registration = token.Register(() => observed.TrySetResult());
            yield return new ChatResponseUpdate(ChatRole.Assistant, "a ");
            yield return new ChatResponseUpdate(ChatRole.Assistant, "b ");
            held.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
        }

        await using var runtime = await Start(StubChatClient.StreamingOnly(Stream), ct);
        using var person = runtime.As(Who.Person);
        var convId = ConversationId.New();
        var id = runtime.Id(IConversation.Type, IConversation.KeyOf(convId));
        var conversation = runtime.Get<IConversation>(id);

        var deltas = new List<TextDelta>();
        await using var listen = await runtime.Services.GetRequiredService<IClusterListeners>()
            .Listen<TextDelta>("test-stop-deltas", (pub, delta, _) =>
            {
                if (pub == id) { lock (deltas) { deltas.Add(delta); } }
                return Task.CompletedTask;
            });

        await conversation.Seat("ino", new AgentDefinition { Instructions = "x" });
        await conversation.Say("go");
        await held.Task.WaitAsync(Within, ct);
        await WaitUntil(async () => (await conversation.Read()).Active?.Reply == "a b ", ct);

        await conversation.Stop();
        await observed.Task.WaitAsync(TimeSpan.FromSeconds(2), ct);

        var view = await WaitUntilIdle(conversation, minRuns: 1, ct);
        var run = Assert.Single(view.Runs);
        Assert.Equal((AgentRunStatus.Cancelled, "a b "), (run.Status, run.Reply));

        // The two deltas sent before the stop arrive on their own path, possibly after the run is idle.
        await WaitUntil(() => { lock (deltas) { return Task.FromResult(deltas.Count >= 2); } }, ct);
        int count;
        lock (deltas) { count = deltas.Count; }
        Assert.True(count >= 2);
        await Task.Delay(300, ct);
        lock (deltas) { Assert.Equal(count, deltas.Count); }
    }

    [Fact]
    public async Task TextDeltaReachesASessionSynapseOverSignalLogLive()
    {
        var ct = TestContext.Current.CancellationToken;
        static async IAsyncEnumerable<ChatResponseUpdate> Stream(
            IReadOnlyList<ChatMessage> _,
            ChatOptions? __,
            [EnumeratorCancellation] CancellationToken token)
        {
            yield return new ChatResponseUpdate(ChatRole.Assistant, "one ");
            yield return new ChatResponseUpdate(ChatRole.Assistant, "two ");
            yield return new ChatResponseUpdate(ChatRole.Assistant, "three");
            await Task.CompletedTask;
        }

        await using var runtime = await Start(StubChatClient.StreamingOnly(Stream), ct);
        using var person = runtime.As(Who.Person);
        var convId = ConversationId.New();
        var id = runtime.Id(IConversation.Type, IConversation.KeyOf(convId));
        var conversation = runtime.Get<IConversation>(id);

        await conversation.Seat("ino", new AgentDefinition { Instructions = "x" });
        var beforeRevision = (await conversation.Read()).Revision;

        var received = new List<(string Alias, long Seq, string? Delta, int? At, string? Entry)>();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(Within);

        await foreach (var sig in SignalLog.Live(
            runtime.Services,
            id,
            ["conversation.text-delta", "conversation.changed"],
            "test-live-" + Guid.NewGuid().ToString("N"),
            () => conversation.Say("stream live"),
            limit.Token))
        {
            if (sig.Alias == "conversation.text-delta")
            {
                var delta = sig.Payload.GetProperty("delta").GetString();
                var at = sig.Payload.GetProperty("at").GetInt32();
                var entry = sig.Payload.GetProperty("entry").GetString();
                received.Add((sig.Alias, sig.Sequence, delta, at, entry));
            }
            else if (sig.Alias == "conversation.changed")
            {
                var rev = sig.Payload.GetProperty("revision").GetInt64();
                if (rev >= beforeRevision + 2)
                {
                    break;
                }
            }
        }

        Assert.Equal(3, received.Count);
        Assert.All(received, r => Assert.Equal(0L, r.Seq));
        Assert.Equal(["one ", "two ", "three"], received.Select(r => r.Delta));
        Assert.Equal([0, 4, 8], received.Select(r => r.At));
        Assert.All(received, r => Assert.EndsWith("/reply", r.Entry ?? string.Empty, StringComparison.Ordinal));
    }

    [Fact]
    public async Task VoicedIsRecordedOncePerId()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var runtime = await Start(StubChatClient.Replying("unused"), ct);
        using var person = runtime.As(Who.Person);
        var convId = ConversationId.New();
        var id = runtime.Id(IConversation.Type, IConversation.KeyOf(convId));
        var conversation = runtime.Get<IConversation>(id);

        await conversation.Voiced("what time is it", "Ten past three.", KnownModels.GptRealtime.Id, "resp_1");
        await conversation.Voiced("what time is it", "Ten past three.", KnownModels.GptRealtime.Id, "resp_1");

        var view = await conversation.Read();
        var said = view.Entries.OfType<Said>().ToArray();
        Assert.Equal(["what time is it", "Ten past three."], said.Select(s => s.Text));
        Assert.Equal(EntryIds.Heard("resp_1"), said[0].Id);
        Assert.Equal(EntryIds.Spoken("resp_1"), said[1].Id);
        Assert.Null(EntryIds.RunOf(said[0].Id));
        Assert.Null(EntryIds.RunOf(said[1].Id));
        Assert.IsType<Participant.Human>(said[0].By);
        Assert.IsType<Participant.Assistant>(said[1].By);
        Assert.Equal(KnownModels.GptRealtime.Id, said[1].Model);
        Assert.Empty(view.Runs);
    }

    [Fact]
    public async Task VoicedIsRefusedWhileARunIsActive()
    {
        var ct = TestContext.Current.CancellationToken;
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        async IAsyncEnumerable<ChatResponseUpdate> Held(
            IReadOnlyList<ChatMessage> _,
            ChatOptions? __,
            [EnumeratorCancellation] CancellationToken token)
        {
            yield return new ChatResponseUpdate(ChatRole.Assistant, "thinking...");
            started.TrySetResult();
            await release.Task.WaitAsync(token);
            yield return new ChatResponseUpdate(ChatRole.Assistant, " done");
        }

        await using var runtime = await Start(StubChatClient.StreamingOnly(Held), ct);
        using var person = runtime.As(Who.Person);
        var convId = ConversationId.New();
        var id = runtime.Id(IConversation.Type, IConversation.KeyOf(convId));
        var conversation = runtime.Get<IConversation>(id);

        await conversation.Seat("ino", new AgentDefinition { Instructions = "x" });
        await conversation.Say("hold");
        await started.Task.WaitAsync(Within, ct);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            conversation.Voiced("heard", "reply", KnownModels.GptRealtime.Id, "resp_active"));

        release.TrySetResult();
        await WaitUntilIdle(conversation, minRuns: 1, ct);
    }

    [Fact]
    public async Task AnAgentCannotVoice()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var runtime = await Start(StubChatClient.Replying("unused"), ct);
        var convId = ConversationId.New();
        var id = runtime.Id(IConversation.Type, IConversation.KeyOf(convId));
        var conversation = runtime.Get<IConversation>(id);

        using var agent = runtime.As(Who.Agent);
        await Assert.ThrowsAsync<DigitalBrain.Rules.RuleViolationException>(() =>
            conversation.Voiced("heard", "reply", KnownModels.GptRealtime.Id, "resp_agent"));
    }

    private static IEnumerable<string> AllText(ConversationView view)
    {
        foreach (var entry in view.Entries)
        {
            switch (entry)
            {
                case Said s: yield return s.Text; break;
                case Called c: yield return c.ArgsJson; break;
                case Returned r:
                    yield return r.ResultJson;
                    if (r.Card?.NodeJson is { } node) { yield return node; }
                    break;
                case Summarized sum: yield return sum.Summary; break;
            }
        }
        foreach (var run in view.Runs)
        {
            if (run.Reply is { } r) { yield return r; }
            if (run.Error is { } e) { yield return e; }
            foreach (var tc in run.ToolCalls)
            {
                yield return tc.Arguments;
                if (tc.Result is { } res) { yield return res; }
                if (tc.Error is { } err) { yield return err; }
            }
        }
    }

    private static async Task<ConversationView> WaitUntilIdle(IConversation conversation, int minRuns, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < Within)
        {
            var view = await conversation.Read();
            if (view.Active is null && view.Runs.Length >= minRuns)
            {
                return view;
            }
            await Task.Delay(30, ct);
        }
        return await conversation.Read();
    }

    private static string Text(List<TextDelta> deltas)
    {
        lock (deltas) { return string.Concat(deltas.Select(d => d.Delta)); }
    }

    private static async Task WaitUntil(Func<Task<bool>> predicate, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < Within)
        {
            if (await predicate())
            {
                return;
            }
            await Task.Delay(30, ct);
        }
        Assert.True(await predicate(), "Condition was not met within timeout.");
    }

    private async Task<INeuronRuntime> Start(
        StubChatClient client,
        CancellationToken ct,
        string? secret = null,
        bool wireSurface = false,
        bool ownedByThePerson = false)
        => await fixture.Start(NeuronRuntimeKind.Silo, ct, siloServices: services =>
        {
            services.AddSingleton<IChatClient>(client);
            if (ownedByThePerson) { services.OwnedBy(); }
            if (wireSurface)
            {
                var compiled = new CompiledTypes([typeof(IAgentContext).Assembly]);
                var observer = new StubBrainObserver(compiled.Entries);
                services.AddSingleton(sp => new NeuronSurface(
                    sp.GetRequiredService<INeuronProxies>(),
                    observer,
                    new NeuronTypeSearch(observer, [], null),
                    callers: sp.GetService<ICallerAmbient>()));
            }
            else
            {
                services.AddSingleton(new NeuronSurface());
            }
            services.AddSingleton<IAiCredentials, NoProviders>();
            if (secret is not null)
            {
                services.AddSingleton<ISecretValueSource>(_ => new StaticSecretSource(secret));
                services.AddSingleton<ISecretRedactor, SecretRedactor>();
            }
            else
            {
                services.AddSingleton<ISecretRedactor, NoSecrets>();
            }
            services.AddOptions<AIOptions>();
            services.AddSingleton<ModelCatalog>();
            services.AddSingleton(new IntoChat.OS.Host.Conversations.ConversationDefaults(
                DefaultAgentId: "ino",
                LegacyAgentKeyPrefix: "ino/conversations/",
                AllowedInviteSurfaces: ["app.ino", "app.friends"]));
        });

    private sealed class StaticSecretSource(params string[] secrets) : ISecretValueSource
    {
        public ValueTask<IReadOnlyList<string>> CurrentValues(CancellationToken cancellationToken)
            => ValueTask.FromResult<IReadOnlyList<string>>(secrets);
    }

    private sealed class NoProviders : IAiCredentials
    {
        public Task<IntegrationSnapshot> StatusOf(string integrationId, CancellationToken cancellationToken = default)
            => Task.FromResult(new IntegrationSnapshot { IntegrationId = integrationId, Status = IntegrationStatus.Unconfigured });
        public Task<long> GenerationOf(string integrationId, CancellationToken cancellationToken = default) => Task.FromResult(0L);
        public Task<ReleasedIntegration> MaterializeAsync(string integrationId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<string> ReleaseSecretAsync(string integrationId, string field, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<string?> BrainKey(string brainId, AiProvider provider, CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
    }

    private sealed class NoSecrets : ISecretRedactor
    {
        public ValueTask<string?> Redact(string? text, CancellationToken cancellationToken) => ValueTask.FromResult(text);
        public ValueTask<int> TailLength(CancellationToken cancellationToken) => ValueTask.FromResult(0);
    }

    private sealed class StubBrainObserver(BrainType[] types) : IBrainObserver
    {
        public IAsyncEnumerable<BrainInstance> Instances<T>(CancellationToken cancellationToken) where T : class
            => AsyncEnumerable.Empty<BrainInstance>();
        public IAsyncEnumerable<BrainInstance> Instances(string? type, CancellationToken cancellationToken = default)
            => AsyncEnumerable.Empty<BrainInstance>();
        public Task<BrainType[]> Types(CancellationToken cancellationToken = default) => Task.FromResult(types);
        public Task<string[]> Brains(CancellationToken cancellationToken = default) => Task.FromResult<string[]>([]);
        public Task<ObservedWire[]> Wires(CancellationToken cancellationToken = default) => Task.FromResult<ObservedWire[]>([]);
        public IAsyncEnumerable<SignalDelivery> Deliveries(CancellationToken cancellationToken = default)
            => AsyncEnumerable.Empty<SignalDelivery>();
        public Task<JsonElement?> State(NeuronId id, CancellationToken cancellationToken = default)
            => Task.FromResult<JsonElement?>(null);
    }
}
