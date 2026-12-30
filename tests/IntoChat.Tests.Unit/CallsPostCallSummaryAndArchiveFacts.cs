#pragma warning disable MEAI001
using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using IntoChat.Access;
using IntoChat.Neurons;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Orleans;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Controls;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Software.Calls;
using IntoChat.Software.Calls.Application;
using IntoChat.Software.Calls.Contracts;
using IntoChat.Software.Calls.Domain;
using IntoChat.Software.Calls.Infrastructure;
using IntoChat.Software.Calls.Infrastructure.Voice;
using IntoChat.Software.Calls.Infrastructure.Wire;
using IntoChat.Software.Calls.Internal;
using IntoChat.Software.Calls.Presentation;
using IntoChat.Testing;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using CallTranscriptLine = IntoChat.Software.Calls.Contracts.CallTranscriptLine;

namespace IntoChat.Tests.Unit;

public sealed class CallsPostCallSummaryAndArchiveFacts
{
    [Fact]
    public void CallSummaryDto_and_CallRecordDto_preserve_backward_compatible_defaults()
    {
        var now = new DateTimeOffset(2026, 7, 1, 12, 0, 0, TimeSpan.Zero);

        var summary = new CallSummaryDto(
            "room-1",
            "voice",
            45,
            ["You", "Ino"],
            ["calendar"],
            [new CallTranscriptLineDto("You", "Let's ship on Friday.", now)],
            now.AddSeconds(-45),
            now);

        Assert.Null(summary.SummaryProse);
        Assert.Null(summary.KeyDecisions);
        Assert.Null(summary.ActionItems);

        var legacyRecordJson = """
            {
              "callId": "legacy-1",
              "hostBrain": "alice",
              "conversationId": "main",
              "startedAt": "2026-07-01T11:55:00+00:00",
              "endedAt": "2026-07-01T12:00:00+00:00",
              "media": "voice",
              "participants": [],
              "transcript": [],
              "summary": "Voice call · 300 s"
            }
            """;

        var deserialized = JsonSerializer.Deserialize(legacyRecordJson, PluginsMediaJsonContext.Default.CallRecordDto);
        Assert.NotNull(deserialized);
        Assert.Equal("legacy-1", deserialized!.CallId);
        Assert.Null(deserialized.SummaryProse);
        Assert.Null(deserialized.KeyDecisions);
        Assert.Null(deserialized.ActionItems);
        Assert.Null(deserialized.ToolsUsed);
    }

    [Fact]
    public async Task CallSummaryGenerator_uses_AI_when_available_and_falls_back_deterministically_on_failure()
    {
        var now = new DateTimeOffset(2026, 7, 1, 12, 0, 0, TimeSpan.Zero);
        var transcript = new[]
        {
            new CallTranscriptLineDto("Alice", "We decided to launch the beta on Friday.", now),
            new CallTranscriptLineDto("Bob", "I will send the release checklist by tomorrow.", now.AddSeconds(10)),
        };

        var aiJson = """
            {
              "summaryProse": "Alice and Bob finalized the Friday beta launch and assigned the release checklist.",
              "keyDecisions": ["Launch beta on Friday"],
              "actionItems": ["Bob to send the release checklist by tomorrow"]
            }
            """;

        var aiResult = await CallSummaryGenerator.GenerateAsync(
            transcript,
            ["Alice", "Bob"],
            ["tasks"],
            TimeSpan.FromSeconds(120),
            "voice",
            new StubChatClient(aiJson),
            NullLogger.Instance,
            ct: TestContext.Current.CancellationToken);

        Assert.Contains("Friday beta launch", aiResult.SummaryProse, StringComparison.Ordinal);
        Assert.Contains("Launch beta on Friday", aiResult.KeyDecisions);
        Assert.Contains("Bob to send the release checklist by tomorrow", aiResult.ActionItems);

        var fallbackResult = await CallSummaryGenerator.GenerateAsync(
            transcript,
            ["Alice", "Bob"],
            ["tasks"],
            TimeSpan.FromSeconds(120),
            "voice",
            new ThrowingChatClient(),
            NullLogger.Instance,
            ct: TestContext.Current.CancellationToken);

        Assert.Contains("Voice call (2m 00s) with Alice, Bob.", fallbackResult.SummaryProse, StringComparison.Ordinal);
        Assert.Contains("2 transcript lines captured.", fallbackResult.SummaryProse, StringComparison.Ordinal);
        Assert.Contains("Tools used: tasks.", fallbackResult.SummaryProse, StringComparison.Ordinal);
        Assert.Contains(fallbackResult.KeyDecisions, d => d.Contains("decided to launch", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(fallbackResult.ActionItems, a => a.Contains("release checklist", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task PostCallSummaryAsync_posts_structured_markdown_with_duration_participants_decisions_actions_and_tools()
    {
        var now = new DateTimeOffset(2026, 7, 1, 12, 0, 0, TimeSpan.Zero);
        var sink = new CapturingTurnSink();
        var proxies = new SingleProxyProvider(sink);
        var thread = ChatThreadHandle.For(proxies, new BrainId("alice"), "main");

        var summary = new CallSummaryDto(
            RoomId: "standup",
            Mode: "voice",
            DurationSeconds: 185,
            Participants: ["Alice", "Ino"],
            ToolsUsed: ["calendar", "tasks"],
            Transcript:
            [
                new CallTranscriptLineDto("Alice", "We agreed to ship v2 next week.", now),
                new CallTranscriptLineDto("Ino", "I will create the launch tasks.", now.AddSeconds(5)),
            ],
            StartedAt: now.AddSeconds(-185),
            EndedAt: now,
            SummaryProse: "Aligned on shipping v2 next week with launch tasks tracked.",
            KeyDecisions: ["Ship v2 next week"],
            ActionItems: ["Create launch tasks"]);

        await thread.PostCallSummaryAsync(summary, "post-1", TestContext.Current.CancellationToken);

        var posted = sink.FullText;
        Assert.Contains("### Voice Call Summary (3m 05s)", posted, StringComparison.Ordinal);
        Assert.Contains("**Participants:** Alice, Ino", posted, StringComparison.Ordinal);
        Assert.Contains("#### Summary", posted, StringComparison.Ordinal);
        Assert.Contains("Aligned on shipping v2 next week", posted, StringComparison.Ordinal);
        Assert.Contains("#### Key Decisions", posted, StringComparison.Ordinal);
        Assert.Contains("- Ship v2 next week", posted, StringComparison.Ordinal);
        Assert.Contains("#### Action Items", posted, StringComparison.Ordinal);
        Assert.Contains("- [ ] Create launch tasks", posted, StringComparison.Ordinal);
        Assert.Contains("**Tools Used:** calendar, tasks", posted, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TalkWebSocketEndpoint_cascaded_1to1_call_posts_structured_summary_on_call_end()
    {
        var sink = new CapturingTurnSink();
        var proxies = new SingleProxyProvider(sink);
        var caller = Caller.OfPerson(new BrainId("alice"), "alice");
        Assert.True(ConversationId.TryParse("conv-talk-1", out var conversation));

        var stt = new FakeSttClient("We decided to ship today.");
        var tts = new FakeTtsClient();
        var chat = new StubChatClient("Understood. I will follow up with the team.");
        var cascaded = new CascadedVoicePipeline(
            stt,
            tts,
            new EnergyVoiceActivityDetector(),
            (_, _) => Task.FromResult<IChatClient>(chat));

        var socket = new FakeWebSocket([
            """{"type":"text_turn","text":"We decided to ship today and I will send notes."}""",
            """{"type":"end"}""",
        ]);

        await TalkWebSocketEndpoint.RunCascadedDuplexAsync(
            socket,
            caller,
            conversation,
            cascaded,
            TimeProvider.System,
            NullLogger.Instance,
            TestContext.Current.CancellationToken,
            neuronProxies: proxies,
            recordRecorder: null,
            summaryChatClient: new StubChatClient("""{"summaryProse":"Confirmed shipping today.","keyDecisions":["Ship today"],"actionItems":["Send notes"]}"""));

        var posted = sink.FullText;
        Assert.Contains("### Voice Call Summary", posted, StringComparison.Ordinal);
        Assert.Contains("Confirmed shipping today.", posted, StringComparison.Ordinal);
        Assert.Contains("- Ship today", posted, StringComparison.Ordinal);
        Assert.Contains("- [ ] Send notes", posted, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CallsScreen_end_call_opens_post_call_review_and_archive_review_with_search_copy_export_and_followup()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = await SoftwareTestHarness<CallsSoftware>.StartAsync(
            SoftwareRuntimeMode.InMemory,
            defaultBrain: "alice",
            configureFakes: services => services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build()),
            ct: ct);

        using var scope = OrleansCallerAmbient.Instance.Enter(Caller.OfPerson(new BrainId("alice"), "alice"));
        var now = TimeProvider.System.GetUtcNow();

        var archive = harness.Get<ICallArchive>(ICallArchive.DefaultKey);
        await archive.SaveHostedAsync(
            new CallRecordDto(
                CallId: "weekly-sync",
                HostBrain: "alice",
                ConversationId: "main",
                StartedAt: now.AddMinutes(-15),
                EndedAt: now.AddMinutes(-5),
                Media: "voice",
                Participants:
                [
                    new CallRecordParticipantDto("alice", "alice", "Alice", CallRecordParticipantDto.RoleHost),
                    new CallRecordParticipantDto("bob", "bob", "Bob", CallRecordParticipantDto.RoleParticipant),
                ],
                Transcript:
                [
                    new CallTranscriptLine("t1", "alice", "Alice", "We decided to move the deadline to Friday.", now.AddMinutes(-14)),
                    new CallTranscriptLine("t2", "bob", "Bob", "I will update the roadmap document.", now.AddMinutes(-12)),
                ],
                Summary: "Voice call · 10m 00s",
                SummaryProse: "Alice and Bob agreed to shift the deadline to Friday.",
                KeyDecisions: ["Move deadline to Friday"],
                ActionItems: ["Update roadmap document"],
                ToolsUsed: ["docs"]),
            [],
            ct);

        var screen = (CallsScreen)harness.Get<ICallsScreen>("default");
        await screen.On(new CallsRefreshArchive());

        var lobbyJson = ViewValidation.Serialize(screen.Render());
        Assert.Contains("panel:recent-calls", lobbyJson, StringComparison.Ordinal);
        Assert.Contains("archive:weekly-sync", lobbyJson, StringComparison.Ordinal);

        await screen.On(new CallsOpenArchivedCall("weekly-sync"));
        var reviewJson = ViewValidation.Serialize(screen.Render());
        Assert.Contains("panel:call-review", reviewJson, StringComparison.Ordinal);
        Assert.Contains("Alice and Bob agreed to shift the deadline to Friday.", reviewJson, StringComparison.Ordinal);
        Assert.Contains("Move deadline to Friday", reviewJson, StringComparison.Ordinal);
        Assert.Contains("Update roadmap document", reviewJson, StringComparison.Ordinal);
        Assert.Contains("\"key\":\"btn:copy-summary\"", reviewJson, StringComparison.Ordinal);
        Assert.Contains("\"intentKind\":\"Copy\"", reviewJson, StringComparison.Ordinal);
        Assert.Contains("\"selectable\":true", reviewJson, StringComparison.Ordinal);

        await screen.On(new CallsSetTranscriptSearch("roadmap"));
        var filteredReviewJson = ViewValidation.Serialize(screen.Render());
        var reviewTxStart = filteredReviewJson.IndexOf("\"key\":\"review-tx:", StringComparison.Ordinal);
        Assert.True(reviewTxStart >= 0);
        var filteredReviewTx = filteredReviewJson[reviewTxStart..];
        Assert.Contains("update the roadmap document", filteredReviewTx, StringComparison.Ordinal);
        Assert.DoesNotContain("move the deadline to Friday", filteredReviewTx, StringComparison.Ordinal);

        await screen.On(new CallsSetTranscriptSearch(""));
        var restoredReviewJson = ViewValidation.Serialize(screen.Render());
        var restoredTxStart = restoredReviewJson.IndexOf("\"key\":\"review-tx:", StringComparison.Ordinal);
        Assert.True(restoredTxStart >= 0);
        Assert.Contains("move the deadline to Friday", restoredReviewJson[restoredTxStart..], StringComparison.Ordinal);

        await screen.On(new CallsExportTranscript("weekly-sync"));
        var exportedJson = ViewValidation.Serialize(screen.Render());
        Assert.Contains("Exported transcript for", exportedJson, StringComparison.Ordinal);
        Assert.Contains("weekly-sync", exportedJson, StringComparison.Ordinal);
        Assert.Contains("(2 lines).", exportedJson, StringComparison.Ordinal);

        await screen.On(new CallsCloseReview());
        await screen.On(new CallsScreenJoinRoom("design-review"));
        await screen.On(new CallsAppendUtterance("You|We decided to use warm paper theme."));
        await screen.On(new CallsAppendUtterance("Assistant|I will prepare the token export."));

        var liveJson = ViewValidation.Serialize(screen.Render());
        Assert.Contains("\"key\":\"scroll:live-transcript\"", liveJson, StringComparison.Ordinal);
        Assert.Contains("\"stickToBottom\":true", liveJson, StringComparison.Ordinal);
        Assert.Contains("\"key\":\"textbox:transcript-search\"", liveJson, StringComparison.Ordinal);
        Assert.Contains("\"key\":\"btn:copy-transcript\"", liveJson, StringComparison.Ordinal);
        Assert.Contains("\"key\":\"btn:export-transcript\"", liveJson, StringComparison.Ordinal);

        await screen.On(new CallsSetTranscriptSearch("token"));
        var filteredLiveJson = ViewValidation.Serialize(screen.Render());
        var liveScrollStart = filteredLiveJson.IndexOf("\"key\":\"scroll:live-transcript\"", StringComparison.Ordinal);
        var liveScrollEnd = filteredLiveJson.IndexOf("\"top\":", liveScrollStart, StringComparison.Ordinal);
        Assert.True(liveScrollStart >= 0 && liveScrollEnd > liveScrollStart);
        var filteredLiveScroll = filteredLiveJson[liveScrollStart..liveScrollEnd];
        Assert.Contains("prepare the token export", filteredLiveScroll, StringComparison.Ordinal);
        Assert.DoesNotContain("use warm paper theme", filteredLiveScroll, StringComparison.Ordinal);

        await screen.On(new CallsSetTranscriptSearch(""));
        await screen.On(new CallsLeaveRoom());

        var postCallJson = ViewValidation.Serialize(screen.Render());
        Assert.Contains("panel:call-review", postCallJson, StringComparison.Ordinal);
        Assert.Contains("panel:call-review-summary", postCallJson, StringComparison.Ordinal);
        Assert.Contains("warm paper theme", postCallJson, StringComparison.Ordinal);
        Assert.Contains("token export", postCallJson, StringComparison.Ordinal);
    }

    private sealed class StubChatClient(string reply) : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
            => Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, reply)));

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.Yield();
            yield return new ChatResponseUpdate(ChatRole.Assistant, reply);
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private sealed class ThrowingChatClient : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
            => throw new TimeoutException("Summarizer timed out.");

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
            => throw new TimeoutException("Summarizer timed out.");

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private sealed class CapturingTurnSink : IAgentTurnSink
    {
        private readonly StringBuilder _sb = new();
        public string FullText => _sb.ToString();

        public Task<string> BeginReplyAsync(string agentHandle, string? inReplyToEntryId = null, CancellationToken ct = default)
            => Task.FromResult("reply-1");

        public Task StreamEventAsync(AgentTurnStreamEvent evt, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task StreamDeltaAsync(string replyId, string chunk, CancellationToken ct = default)
        {
            _sb.Append(chunk);
            return Task.CompletedTask;
        }

        public Task CompleteReplyAsync(string replyId, UiCardPayload[]? cards = null, string? modelId = null, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task FailReplyAsync(string replyId, string error, CancellationToken ct = default)
            => Task.CompletedTask;

        Task INeuron.Fire(Impulse<Signal> impulse) => Task.CompletedTask;
        IAsyncEnumerable<Impulse<Signal>> INeuron.Propagate(Impulse<Signal> impulse, CancellationToken ct) => AsyncEnumerable.Empty<Impulse<Signal>>();
        Task INeuron.Connect(SynapseEdge edge, CancellationToken ct) => Task.CompletedTask;
        Task INeuron.Disconnect(SynapseId synapseId, CancellationToken ct) => Task.CompletedTask;
        ValueTask<SynapseEdge[]> INeuron.Synapses() => ValueTask.FromResult(Array.Empty<SynapseEdge>());
        Task INeuron.Reinforce(CauseId cause, Outcome outcome, CancellationToken ct) => Task.CompletedTask;
    }

    private sealed class SingleProxyProvider(IAgentTurnSink sink) : INeuronProxies
    {
        public T Get<T>(NeuronId id) where T : class => (T)(object)sink;
    }

    private sealed class FakeSttClient(string transcript) : ISpeechToTextClient
    {
        public Task<SpeechToTextResponse> GetTextAsync(
            Stream audioSpeechStream, SpeechToTextOptions? options = null, CancellationToken cancellationToken = default)
            => Task.FromResult(new SpeechToTextResponse(transcript));

        public async IAsyncEnumerable<SpeechToTextResponseUpdate> GetStreamingTextAsync(
            Stream audioSpeechStream, SpeechToTextOptions? options = null, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.Yield();
            yield return new SpeechToTextResponseUpdate(transcript);
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private sealed class FakeTtsClient : ITextToSpeechClient
    {
        public Task<TextToSpeechResponse> GetAudioAsync(
            string text, TextToSpeechOptions? options = null, CancellationToken cancellationToken = default)
            => Task.FromResult(new TextToSpeechResponse([new DataContent(new byte[480], "audio/pcm;rate=24000")]));

        public async IAsyncEnumerable<TextToSpeechResponseUpdate> GetStreamingAudioAsync(
            string text, TextToSpeechOptions? options = null, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.Yield();
            yield return new TextToSpeechResponseUpdate([new DataContent(new byte[480], "audio/pcm;rate=24000")]);
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private sealed class FakeWebSocket(IEnumerable<string> incoming) : WebSocket
    {
        private readonly ConcurrentQueue<string> _incoming = new(incoming);
        private WebSocketState _state = WebSocketState.Open;

        public override WebSocketCloseStatus? CloseStatus => _state == WebSocketState.Closed ? WebSocketCloseStatus.NormalClosure : null;
        public override string? CloseStatusDescription => null;
        public override WebSocketState State => _state;
        public override string? SubProtocol => null;

        public override void Abort() => _state = WebSocketState.Aborted;
        public override void Dispose() => _state = WebSocketState.Closed;

        public override Task CloseAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken)
        {
            _state = WebSocketState.Closed;
            return Task.CompletedTask;
        }

        public override Task CloseOutputAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken)
        {
            _state = WebSocketState.Closed;
            return Task.CompletedTask;
        }

        public override Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> buffer, CancellationToken cancellationToken)
        {
            if (_incoming.TryDequeue(out var next))
            {
                var bytes = Encoding.UTF8.GetBytes(next);
                bytes.AsSpan().CopyTo(buffer.AsSpan());
                return Task.FromResult(new WebSocketReceiveResult(bytes.Length, WebSocketMessageType.Text, endOfMessage: true));
            }

            _state = WebSocketState.Closed;
            return Task.FromResult(new WebSocketReceiveResult(0, WebSocketMessageType.Close, endOfMessage: true));
        }

        public override Task SendAsync(ArraySegment<byte> buffer, WebSocketMessageType messageType, bool endOfMessage, CancellationToken cancellationToken)
            => Task.CompletedTask;
    }
}
