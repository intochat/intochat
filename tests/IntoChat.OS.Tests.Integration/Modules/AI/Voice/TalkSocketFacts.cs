#pragma warning disable MEAI001 // Integration tests for GET /ai/talk WebSocket endpoint.
using System.Net;
using System.Net.WebSockets;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using IntoChat.OS.Host.Http;
using IntoChat.OS.Host.Primitives;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Voice;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Mcp;
using DigitalBrain.Runtime.Orleans.Hosting;
using global::Microsoft.AspNetCore.Http;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.OS.Modules.AI.Tests.Integration.Voice;

[Collection("VoiceHost")]
public sealed class TalkSocketFacts(VoiceHostFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AudioGoesInAndAudioAndTextComeBack()
    {
        var realtime = new ScriptedRealtimeClient(onFirstAudio: session =>
        {
            session.Emit(new InputAudioTranscriptionRealtimeServerMessage(
                RealtimeServerMessageType.InputAudioTranscriptionCompleted)
            {
                Transcription = "hello",
            });
            session.Emit(new OutputTextAudioRealtimeServerMessage(
                RealtimeServerMessageType.OutputTextDelta)
            {
                ResponseId = "resp_1",
                Text = "Hi there.",
            });
            session.Emit(new OutputTextAudioRealtimeServerMessage(
                RealtimeServerMessageType.OutputAudioDelta)
            {
                ResponseId = "resp_1",
                Audio = Convert.ToBase64String(new byte[480]),
            });
            session.Emit(new ResponseCreatedRealtimeServerMessage(
                RealtimeServerMessageType.ResponseDone)
            {
                ResponseId = "resp_1",
                Status = RealtimeResponseStatus.Completed,
            });
        });

        var stub = new StubVoiceClients(
            talk: (_, _, _) => Task.FromResult(new TalkVoice(realtime, KnownModels.GptRealtime.Id, RecordsItself: false, InputRate: 24_000, Unavailable: null)));

        using var _ = fixture.UseClients(stub);
        var host = fixture.Host;

        var conversation = ConversationId.New();
        using var ws = await ConnectTalkAsync(host, conversation.Value, Ct);
        await ws.SendAsync(new byte[320], WebSocketMessageType.Binary, endOfMessage: true, Ct);

        var frames = await ReadUntilAsync(ws, static frame => frame is TalkState { State: "listening" }, Ct);

        Assert.Equal("hello", Assert.Single(frames.OfType<TalkHeard>()).Text);
        Assert.Equal("Hi there.", string.Concat(frames.OfType<TalkReply>().Select(static r => r.Text)));
        Assert.Contains(frames, static f => f is byte[] { Length: > 0 });
        Assert.Equal(320 * 24 / 16, realtime.ReceivedAudioBytes);

        await SendEventAsync(ws, new TalkEnd(), Ct);
    }

    [Fact]
    public async Task ACloudExchangeIsRecordedAsTwoSaids()
    {
        var realtime = new ScriptedRealtimeClient(onFirstAudio: session =>
        {
            session.Emit(new InputAudioTranscriptionRealtimeServerMessage(
                RealtimeServerMessageType.InputAudioTranscriptionCompleted)
            {
                Transcription = "what time is it",
            });
            session.Emit(new OutputTextAudioRealtimeServerMessage(
                RealtimeServerMessageType.OutputAudioTranscriptionDelta)
            {
                ResponseId = "resp_cloud_1",
                Text = "Ten past ",
            });
            session.Emit(new OutputTextAudioRealtimeServerMessage(
                RealtimeServerMessageType.OutputAudioTranscriptionDelta)
            {
                ResponseId = "resp_cloud_1",
                Text = "three.",
            });
            session.Emit(new OutputTextAudioRealtimeServerMessage(
                RealtimeServerMessageType.OutputAudioDelta)
            {
                ResponseId = "resp_cloud_1",
                Audio = Convert.ToBase64String(new byte[240]),
            });
            session.Emit(new ResponseCreatedRealtimeServerMessage(
                RealtimeServerMessageType.ResponseDone)
            {
                ResponseId = "resp_cloud_1",
                Status = RealtimeResponseStatus.Completed,
            });
        });

        string? recordedBrain = null;
        var stub = new StubVoiceClients(
            talk: (brain, _, _) =>
            {
                recordedBrain = brain;
                return Task.FromResult(new TalkVoice(realtime, KnownModels.GptRealtime.Id, RecordsItself: false, InputRate: 24_000, Unavailable: null));
            });

        using var clients = fixture.UseClients(stub);
        var host = fixture.Host;

        var conversation = ConversationId.New();
        using var ws = await ConnectTalkAsync(host, conversation.Value, Ct);
        await ws.SendAsync(new byte[320], WebSocketMessageType.Binary, endOfMessage: true, Ct);
        _ = await ReadUntilAsync(ws, static frame => frame is TalkState { State: "listening" }, Ct);
        await SendEventAsync(ws, new TalkEnd(), Ct);

        Assert.False(string.IsNullOrWhiteSpace(recordedBrain));
        var view = await ReadOwnerConversationAsync(host, recordedBrain!, conversation);
        var said = view.Entries.OfType<Said>().ToArray();
        Assert.Equal(["what time is it", "Ten past three."], said.Select(static s => s.Text));
        Assert.Equal(EntryIds.Heard("resp_cloud_1"), said[0].Id);
        Assert.Equal(EntryIds.Spoken("resp_cloud_1"), said[1].Id);
        Assert.IsType<Participant.Human>(said[0].By);
        Assert.IsType<Participant.Assistant>(said[1].By);
        Assert.Equal(KnownModels.GptRealtime.Id, said[1].Model);
    }

    [Fact]
    public async Task CloudRealtimeToolCallDelegatesToBrainAndContinuesResponse()
    {
        var toolResultReceived = new TaskCompletionSource<FunctionResultContent>(TaskCreationOptions.RunContinuationsAsynchronously);
        var continueRequested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var createResponseCount = 0;

        var realtime = new ScriptedRealtimeClient(
            onFirstAudio: session =>
            {
                session.Emit(new InputAudioTranscriptionRealtimeServerMessage(
                    RealtimeServerMessageType.InputAudioTranscriptionCompleted)
                {
                    Transcription = "check my memory",
                });
                session.Emit(new ResponseOutputItemRealtimeServerMessage(
                    RealtimeServerMessageType.ResponseOutputItemDone)
                {
                    ResponseId = "resp_tool_1",
                    Item = new RealtimeConversationItem(
                    [
                        new FunctionCallContent("call_42", TalkEndpoint.BrainTurnToolName, new Dictionary<string, object?> { ["request"] = "check my memory" }),
                    ]),
                });
                session.Emit(new ResponseCreatedRealtimeServerMessage(
                    RealtimeServerMessageType.ResponseDone)
                {
                    ResponseId = "resp_tool_1",
                    Status = RealtimeResponseStatus.Completed,
                });
            },
            onClientMessage: (session, message) =>
            {
                if (message is CreateConversationItemRealtimeClientMessage created
                    && created.Item?.Contents.OfType<FunctionResultContent>().FirstOrDefault() is { } result)
                {
                    toolResultReceived.TrySetResult(result);
                }
                else if (message is CreateResponseRealtimeClientMessage)
                {
                    Interlocked.Increment(ref createResponseCount);
                    continueRequested.TrySetResult();
                    session.Emit(new OutputTextAudioRealtimeServerMessage(
                        RealtimeServerMessageType.OutputTextDelta)
                    {
                        ResponseId = "resp_tool_2",
                        Text = "I checked with the brain.",
                    });
                    session.Emit(new ResponseCreatedRealtimeServerMessage(
                        RealtimeServerMessageType.ResponseDone)
                    {
                        ResponseId = "resp_tool_2",
                        Status = RealtimeResponseStatus.Completed,
                    });
                }
            });

        var stub = new StubVoiceClients(
            talk: (_, _, _) => Task.FromResult(new TalkVoice(realtime, KnownModels.FoundryGptRealtime.Id, RecordsItself: false, InputRate: 24_000, Unavailable: null)));

        using var clients = fixture.UseClients(stub);
        var host = fixture.Host;

        var conversation = ConversationId.New();
        using var ws = await ConnectTalkAsync(host, conversation.Value, Ct);
        await ws.SendAsync(new byte[320], WebSocketMessageType.Binary, endOfMessage: true, Ct);

        var frames = await ReadUntilAsync(ws, static frame => frame is TalkState { State: "listening" }, Ct);

        Assert.NotNull(realtime.LastOptions?.Tools);
        Assert.Contains(realtime.LastOptions!.Tools!, static t => string.Equals(t.Name, TalkEndpoint.BrainTurnToolName, StringComparison.Ordinal));
        var toolResult = await toolResultReceived.Task.WaitAsync(TimeSpan.FromSeconds(5), Ct);
        Assert.Equal("call_42", toolResult.CallId);
        Assert.NotNull(toolResult.Result);
        await continueRequested.Task.WaitAsync(TimeSpan.FromSeconds(5), Ct);
        Assert.Equal(1, Volatile.Read(ref createResponseCount));
        Assert.Single(frames.OfType<TalkState>(), static s => s.State == "listening");
        Assert.Equal("I checked with the brain.", string.Concat(frames.OfType<TalkReply>().Select(static r => r.Text)));

        await SendEventAsync(ws, new TalkEnd(), Ct);
    }

    [Fact]
    public async Task MidToolBargeInIsNonBlockingAndEmitsCancelImmediately()
    {
        var toolCallEmitted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ScriptedRealtimeSession? activeSession = null;

        var realtime = new ScriptedRealtimeClient(
            onFirstAudio: session =>
            {
                activeSession = session;
                session.Emit(new InputAudioTranscriptionRealtimeServerMessage(
                    RealtimeServerMessageType.InputAudioTranscriptionCompleted)
                {
                    Transcription = "do a slow tool",
                });
                session.Emit(new ResponseOutputItemRealtimeServerMessage(
                    RealtimeServerMessageType.ResponseOutputItemDone)
                {
                    ResponseId = "resp_barge_1",
                    Item = new RealtimeConversationItem(
                    [
                        new FunctionCallContent("call_barge_1", TalkEndpoint.BrainTurnToolName, new Dictionary<string, object?> { ["request"] = "do a slow tool" }),
                    ]),
                });
                session.Emit(new ResponseCreatedRealtimeServerMessage(
                    RealtimeServerMessageType.ResponseDone)
                {
                    ResponseId = "resp_barge_1",
                    Status = RealtimeResponseStatus.Completed,
                });
                toolCallEmitted.TrySetResult();
            });

        var stub = new StubVoiceClients(
            talk: (_, _, _) => Task.FromResult(new TalkVoice(realtime, KnownModels.FoundryGptRealtime.Id, RecordsItself: false, InputRate: 24_000, Unavailable: null)));

        using var clients = fixture.UseClients(stub);
        var host = fixture.Host;

        var conversation = ConversationId.New();
        using var ws = await ConnectTalkAsync(host, conversation.Value, Ct);
        await ws.SendAsync(new byte[320], WebSocketMessageType.Binary, endOfMessage: true, Ct);
        await toolCallEmitted.Task.WaitAsync(TimeSpan.FromSeconds(5), Ct);

        // Trigger server-side barge-in while run_brain_turn is running in the background.
        activeSession!.Emit(new RealtimeServerMessage { Type = LocalTalk.Interrupted });

        var frames = await ReadUntilAsync(ws, static frame => frame is TalkCancel, Ct);
        Assert.Contains(frames, static f => f is TalkCancel);

        await SendEventAsync(ws, new TalkEnd(), Ct);
    }

    [Fact]
    public async Task ALocalExchangeIsNotRecordedTwice()
    {
        var realtime = new ScriptedRealtimeClient(onFirstAudio: session =>
        {
            session.Emit(new InputAudioTranscriptionRealtimeServerMessage(
                RealtimeServerMessageType.InputAudioTranscriptionCompleted)
            {
                Transcription = "local hello",
            });
            session.Emit(new OutputTextAudioRealtimeServerMessage(
                RealtimeServerMessageType.OutputTextDelta)
            {
                ResponseId = "local_1",
                Text = "Local reply.",
            });
            session.Emit(new ResponseCreatedRealtimeServerMessage(
                RealtimeServerMessageType.ResponseDone)
            {
                ResponseId = "local_1",
                Status = RealtimeResponseStatus.Completed,
            });
        });

        string? recordedBrain = null;
        var stub = new StubVoiceClients(
            talk: (brain, _, _) =>
            {
                recordedBrain = brain;
                return Task.FromResult(new TalkVoice(realtime, Model: null, RecordsItself: true, InputRate: 16_000, Unavailable: null));
            });

        using var clients = fixture.UseClients(stub);
        var host = fixture.Host;

        var conversation = ConversationId.New();
        using var ws = await ConnectTalkAsync(host, conversation.Value, Ct);
        await ws.SendAsync(new byte[320], WebSocketMessageType.Binary, endOfMessage: true, Ct);
        _ = await ReadUntilAsync(ws, static frame => frame is TalkState { State: "listening" }, Ct);
        await SendEventAsync(ws, new TalkEnd(), Ct);

        // Because RecordsItself is true and this stub realtime client does not call Say, TalkEndpoint must NOT call Voiced.
        Assert.False(string.IsNullOrWhiteSpace(recordedBrain));
        var view = await ReadOwnerConversationAsync(host, recordedBrain!, conversation);
        Assert.Empty(view.Entries.OfType<Said>());
    }

    [Fact]
    public async Task BargeInIsForwardedAsCancel()
    {
        var realtime = new ScriptedRealtimeClient(onFirstAudio: session =>
        {
            session.Emit(new RealtimeServerMessage { Type = LocalTalk.Interrupted });
        });

        var stub = new StubVoiceClients(
            talk: (_, _, _) => Task.FromResult(new TalkVoice(realtime, Model: null, RecordsItself: true, InputRate: 16_000, Unavailable: null)));

        using var clients = fixture.UseClients(stub);
        var host = fixture.Host;

        var conversation = ConversationId.New();
        using var ws = await ConnectTalkAsync(host, conversation.Value, Ct);
        await ws.SendAsync(new byte[320], WebSocketMessageType.Binary, endOfMessage: true, Ct);

        var frames = await ReadUntilAsync(ws, static frame => frame is TalkCancel, Ct);
        Assert.Contains(frames, static f => f is TalkCancel);

        await SendEventAsync(ws, new TalkEnd(), Ct);
    }

    [Fact]
    public async Task ACrossSiteOriginIsRefused()
    {
        var realtime = new ScriptedRealtimeClient();
        var stub = new StubVoiceClients(
            talk: (_, _, _) => Task.FromResult(new TalkVoice(realtime, Model: null, RecordsItself: true, InputRate: 16_000, Unavailable: null)));

        using var clients = fixture.UseClients(stub);
        var host = fixture.Host;

        var conversation = ConversationId.New();
        using var ws = new ClientWebSocket();
        ws.Options.SetRequestHeader(PresenceProof.HeaderName, host.PresenceToken);
        ws.Options.SetRequestHeader("Origin", "https://evil.example");
        ws.Options.CollectHttpResponseDetails = true;

        var error = await Assert.ThrowsAsync<WebSocketException>(() =>
            ws.ConnectAsync(TalkUri(host, conversation.Value), Ct));

        Assert.Equal(HttpStatusCode.Forbidden, ws.HttpStatusCode);
    }

    [Fact]
    public async Task AnAppCallerIsRefused()
    {
        var realtime = new ScriptedRealtimeClient();
        var stub = new StubVoiceClients(
            talk: (_, _, _) => Task.FromResult(new TalkVoice(realtime, Model: null, RecordsItself: true, InputRate: 16_000, Unavailable: null)));

        using var clients = fixture.UseClients(stub);
        var host = fixture.Host;

        var edge = IntoChat.OS.Tests.TestEdge.Authority;
        var owner = new Actor.Person("owner", "owner");
        var brain = new BrainId("owner");
        using var callerScope = fixture.OverrideCaller(edge.App("some-app", owner, brain));

        using var ws = new ClientWebSocket();
        ws.Options.SetRequestHeader(PresenceProof.HeaderName, host.PresenceToken);
        ws.Options.CollectHttpResponseDetails = true;

        _ = await Assert.ThrowsAsync<WebSocketException>(() =>
            ws.ConnectAsync(TalkUri(host, ConversationId.New().Value), Ct));

        Assert.Equal(HttpStatusCode.Forbidden, ws.HttpStatusCode);
    }

    [Fact]
    public async Task UnavailableTalkSaysWhyAndCloses()
    {
        var stub = new StubVoiceClients(
            talk: (_, _, _) => Task.FromResult(new TalkVoice(null, null, RecordsItself: true, InputRate: 16_000,
                "Talk needs Speak: Kokoro 82M is not installed.")));

        using var _ = fixture.UseClients(stub);
        var host = fixture.Host;

        using var ws = await ConnectTalkAsync(host, ConversationId.New().Value, Ct);
        var (frames, closeStatus) = await ReadUntilClosedAsync(ws, Ct);

        var error = Assert.Single(frames.OfType<TalkError>());
        Assert.Contains("Kokoro 82M", error.Message, StringComparison.Ordinal);
        Assert.Equal(WebSocketCloseStatus.InternalServerError, closeStatus);
    }

    [Fact]
    public async Task TicketFlowAuthenticatesWebSocketSingleUseAndRejectsQueryBearerTokens()
    {
        var realtime = new ScriptedRealtimeClient(onFirstAudio: session =>
        {
            session.Emit(new RealtimeServerMessage
            {
                Type = LocalTalk.ToolEvent,
                RawRepresentation = new TalkTool("call_local_1", "memory_search", "running", "Memory search"),
            });
            session.Emit(new ResponseCreatedRealtimeServerMessage(
                RealtimeServerMessageType.ResponseDone)
            {
                ResponseId = "local_ticket_1",
                Status = RealtimeResponseStatus.Completed,
            });
        });

        var stub = new StubVoiceClients(
            talk: (_, _, _) => Task.FromResult(new TalkVoice(realtime, Model: null, RecordsItself: true, InputRate: 16_000, Unavailable: null)));

        using var clients = fixture.UseClients(stub);
        var host = fixture.Host;
        var conversation = ConversationId.New();

        // Mint a single-use opaque ticket via POST /ai/talk/ticket.
        using var mintResponse = await host.PostJsonAsync(
            "/ai/talk/ticket",
            JsonSerializer.Serialize(new { conversation = conversation.Value }),
            Ct);
        Assert.Equal(HttpStatusCode.OK, mintResponse.StatusCode);
        var mintJson = await mintResponse.Content.ReadAsStringAsync(Ct);
        using var doc = JsonDocument.Parse(mintJson);
        var ticket = doc.RootElement.GetProperty("ticket").GetString();
        Assert.False(string.IsNullOrWhiteSpace(ticket));
        Assert.Equal(30, doc.RootElement.GetProperty("expiresInSeconds").GetInt32());

        // Connect WITHOUT Presence/Authorization headers using only ?conversation=...&ticket=... (browser WebSocket flow).
        var ticketUri = new UriBuilder(TalkUri(host, conversation.Value))
        {
            Query = $"conversation={Uri.EscapeDataString(conversation.Value)}&ticket={Uri.EscapeDataString(ticket!)}",
        }.Uri;

        using (var ws = new ClientWebSocket())
        {
            await ws.ConnectAsync(ticketUri, Ct);
            await ws.SendAsync(new byte[320], WebSocketMessageType.Binary, endOfMessage: true, Ct);
            var frames = await ReadUntilAsync(ws, static frame => frame is TalkState { State: "listening" }, Ct);
            var tool = Assert.Single(frames.OfType<TalkTool>());
            Assert.Equal("call_local_1", tool.CallId);
            Assert.Equal("memory_search", tool.Name);
            Assert.Equal("running", tool.Status);
            await SendEventAsync(ws, new TalkEnd(), Ct);
        }

        // Replaying the same single-use ticket must be rejected with 401.
        using (var replayWs = new ClientWebSocket())
        {
            replayWs.Options.CollectHttpResponseDetails = true;
            _ = await Assert.ThrowsAsync<WebSocketException>(() => replayWs.ConnectAsync(ticketUri, Ct));
            Assert.Equal(HttpStatusCode.Unauthorized, replayWs.HttpStatusCode);
        }

        // Query-string bearer tokens must always be rejected with 401.
        var bearerQueryUri = new UriBuilder(TalkUri(host, conversation.Value))
        {
            Query = $"conversation={Uri.EscapeDataString(conversation.Value)}&access_token=stolen-bearer",
        }.Uri;
        using var bearerWs = new ClientWebSocket();
        bearerWs.Options.SetRequestHeader(PresenceProof.HeaderName, host.PresenceToken);
        bearerWs.Options.CollectHttpResponseDetails = true;
        _ = await Assert.ThrowsAsync<WebSocketException>(() => bearerWs.ConnectAsync(bearerQueryUri, Ct));
        Assert.Equal(HttpStatusCode.Unauthorized, bearerWs.HttpStatusCode);
    }

    private static Uri TalkUri(VoiceHostHarness host, string conversation)
    {
        var builder = new UriBuilder(host.BaseAddress)
        {
            Scheme = host.BaseAddress.Scheme == Uri.UriSchemeHttps ? "wss" : "ws",
            Path = "/ai/talk",
            Query = $"conversation={Uri.EscapeDataString(conversation)}",
        };
        return builder.Uri;
    }

    // The redesign's call journey: a spoken question goes through the call, Ino reads Muncly CRM (list_records over MCP),
    // the reply is spoken back with the tool shown live, and the call leaves its transcript in the Ino thread.
    [Fact]
    public async Task ASpokenQuestionReadsMunclyRecordsAndTheCallLeavesItsTranscriptInTheThread()
    {
        await using var crm = await FakeMunclyMcp.StartAsync(Ct);
        var script = IntoChat.OS.Tests.Support.Fakes.AI.LlmScript.New()
            .Turn(t => t.CallsTool("muncly_crm_list_records", new { type = "lead" }))
            .Turn(t => t.Says("You have four open leads: Aiko, Priya, Olena and Tom."));
        var offered = new List<string>();
        using var chat = fixture.UseChat(new OfferedToolsRecorder(new IntoChat.OS.Tests.Support.Fakes.AI.ScriptedChatClient(script), offered));

        var spoken = "You have four open leads.";
        var realtime = new ScriptedRealtimeClient(
            onFirstAudio: session =>
            {
                session.Emit(new InputAudioTranscriptionRealtimeServerMessage(RealtimeServerMessageType.InputAudioTranscriptionCompleted)
                {
                    Transcription = "Which of my leads are still open?",
                });
                session.Emit(new ResponseOutputItemRealtimeServerMessage(RealtimeServerMessageType.ResponseOutputItemDone)
                {
                    ResponseId = "resp_call_1",
                    Item = new RealtimeConversationItem(
                    [
                        new FunctionCallContent("call_leads", TalkEndpoint.BrainTurnToolName, new Dictionary<string, object?> { ["request"] = "Which of my leads are still open in Muncly?" }),
                    ]),
                });
                session.Emit(new ResponseCreatedRealtimeServerMessage(RealtimeServerMessageType.ResponseDone) { ResponseId = "resp_call_1", Status = RealtimeResponseStatus.Completed });
            },
            onClientMessage: (session, message) =>
            {
                if (message is CreateResponseRealtimeClientMessage)
                {
                    session.Emit(new OutputTextAudioRealtimeServerMessage(RealtimeServerMessageType.OutputAudioTranscriptionDelta) { ResponseId = "resp_call_2", Text = spoken });
                    session.Emit(new OutputTextAudioRealtimeServerMessage(RealtimeServerMessageType.OutputAudioDelta) { ResponseId = "resp_call_2", Audio = Convert.ToBase64String(new byte[480]) });
                    session.Emit(new ResponseCreatedRealtimeServerMessage(RealtimeServerMessageType.ResponseDone) { ResponseId = "resp_call_2", Status = RealtimeResponseStatus.Completed });
                }
            });

        string? brain = null;
        var host = fixture.Host;
        var stub = new StubVoiceClients(talk: async (b, callConversation, ct) =>
        {
            brain = b;
            // The person connected Muncly CRM before calling.
            var edge = host.Services.GetRequiredService<EdgeAuthority>();
            using (edge.Enter(edge.Person("owner", "owner", new BrainId(b))))
            {
                var connection = SiloNeurons.Get<IMcpToolConnection>(host.Services, IMcpToolConnection.NeuronIdOf(new BrainId(b), "muncly-crm"));
                await connection.ConnectServer(new McpConnectionConfig(crm.Endpoint, "Muncly CRM"), ct);

                // The call is with Ino, seated as the Chat app seats it.
                var thread = SiloNeurons.Get<IConversation>(host.Services, new NeuronId(new BrainId(b), IConversation.Type, IConversation.KeyOf(callConversation)));
                await thread.Seat("ino", IntoChat.OS.Modules.Apps.ChatAssistantDefinition.For(new IntoChat.OS.Modules.Apps.UserSettingsState { DisplayName = "Owner" }));
            }
            return new TalkVoice(realtime, KnownModels.GptRealtime.Id, RecordsItself: false, InputRate: 24_000, Unavailable: null);
        });
        using var clients = fixture.UseClients(stub);

        var conversation = ConversationId.New();
        using var ws = await ConnectTalkAsync(host, conversation.Value, Ct);
        await ws.SendAsync(new byte[320], WebSocketMessageType.Binary, endOfMessage: true, Ct);

        var frames = await ReadUntilAsync(ws, f => f is TalkReply reply && reply.Text.Contains("four open leads", StringComparison.Ordinal), Ct);
        frames.AddRange(await ReadUntilAsync(ws, static f => f is TalkState { State: "listening" }, Ct));

        // Heard, the Muncly tool live while Ino worked, and the spoken reply.
        Assert.Equal("Which of my leads are still open?", Assert.Single(frames.OfType<TalkHeard>()).Text);
        Assert.Contains("list_records", crm.Calls);
        Assert.Contains(frames, static f => f is TalkTool { Name: "muncly_crm_list_records", Status: "done" });
        Assert.Contains(frames, static f => f is byte[] { Length: > 0 });
        Assert.Contains(spoken, string.Concat(frames.OfType<TalkReply>().Select(static r => r.Text)), StringComparison.Ordinal);
        Assert.Contains(script.Calls, static c => c.Name == "muncly_crm_list_records" && c.ResultText.Contains("Aiko", StringComparison.Ordinal));

        await SendEventAsync(ws, new TalkEnd(), Ct);
        await ReadUntilClosedAsync(ws, Ct);

        // The call's summary lands in the Ino thread with its structured transcript.
        Assert.NotNull(brain);
        ConversationView view = null!;
        for (var attempt = 0; attempt < 50; attempt++)
        {
            view = await ReadOwnerConversationAsync(host, brain!, conversation);
            if (view.Entries.OfType<Said>().Any(static s => s.CallSummary is not null)) { break; }
            await Task.Delay(100, Ct);
        }

        var summary = Assert.Single(view.Entries.OfType<Said>(), static s => s.CallSummary is not null);
        Assert.IsType<Participant.Assistant>(summary.By);
        Assert.Equal("voice", summary.CallSummary!.Mode);
        Assert.Contains(summary.CallSummary.Transcript, static line => line.Text.Contains("Which of my leads are still open?", StringComparison.Ordinal));
        Assert.Contains(summary.CallSummary.Transcript, static line => line.Text.Contains("four open leads", StringComparison.Ordinal));
    }

    // Records the tool names a turn offers the model.
    private sealed class OfferedToolsRecorder(IChatClient inner, List<string> offered) : global::Microsoft.Extensions.AI.DelegatingChatClient(inner)
    {
        public override Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            lock (offered) { offered.AddRange(options?.Tools?.Select(static t => t.Name) ?? []); }
            return base.GetResponseAsync(messages, options, cancellationToken);
        }

        public override IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            lock (offered) { offered.AddRange(options?.Tools?.Select(static t => t.Name) ?? []); }
            return base.GetStreamingResponseAsync(messages, options, cancellationToken);
        }
    }

    // A Muncly CRM MCP endpoint with one read-only tool, list_records, answering four open leads.
    private sealed class FakeMunclyMcp : IAsyncDisposable
    {
        private readonly global::Microsoft.AspNetCore.Builder.WebApplication _app;

        private FakeMunclyMcp(global::Microsoft.AspNetCore.Builder.WebApplication app) => _app = app;

        public List<string> Calls { get; } = [];

        public string Endpoint => _app.Urls.Single() + "/api/mcp";

        public static async Task<FakeMunclyMcp> StartAsync(CancellationToken ct)
        {
            var app = global::Microsoft.AspNetCore.Builder.WebApplication.CreateBuilder().Build();
            app.Urls.Add("http://127.0.0.1:0");
            var server = new FakeMunclyMcp(app);
            global::Microsoft.AspNetCore.Builder.EndpointRouteBuilderExtensions.MapPost(app, "/api/mcp", async context =>
            {
                using var request = await JsonDocument.ParseAsync(context.Request.Body, cancellationToken: context.RequestAborted);
                var root = request.RootElement;
                if (!root.TryGetProperty("id", out var id)) { context.Response.StatusCode = 202; return; }
                var method = root.GetProperty("method").GetString();
                if (method is not ("initialize" or "tools/list" or "tools/call"))
                {
                    context.Response.ContentType = "text/event-stream";
                    await context.Response.WriteAsync("event: message\ndata: " + JsonSerializer.Serialize(new { jsonrpc = "2.0", id, error = new { code = -32601, message = "method not found" } }) + "\n\n", context.RequestAborted);
                    return;
                }

                object result = method switch
                {
                    "initialize" => new { protocolVersion = root.GetProperty("params").GetProperty("protocolVersion").GetString(), capabilities = new { tools = new { } }, serverInfo = new { name = "muncly", version = "1" } },
                    "tools/list" => new { tools = new[] { new { name = "list_records", description = "List records of a type", inputSchema = new { type = "object" }, annotations = new { readOnlyHint = true } } } },
                    "tools/call" => server.Call(root.GetProperty("params")),
                    _ => new { },
                };
                context.Response.ContentType = "text/event-stream";
                await context.Response.WriteAsync("event: message\ndata: " + JsonSerializer.Serialize(new { jsonrpc = "2.0", id, result }) + "\n\n", context.RequestAborted);
            });
            await app.StartAsync(ct);
            return server;
        }

        private object Call(JsonElement parameters)
        {
            lock (Calls) { Calls.Add(parameters.GetProperty("name").GetString()!); }
            const string leads = """[{"name":"Aiko Tanaka","stage":"Lead"},{"name":"Priya Nair","stage":"Lead"},{"name":"Olena Kovalenko","stage":"Qualified"},{"name":"Tom Becker","stage":"Negotiation"}]""";
            return new { content = new[] { new { type = "text", text = leads } }, isError = false };
        }

        public ValueTask DisposeAsync() => _app.DisposeAsync();
    }

    private static async Task<ClientWebSocket> ConnectTalkAsync(VoiceHostHarness host, string conversation, CancellationToken ct)
    {
        var ws = new ClientWebSocket();
        ws.Options.SetRequestHeader(PresenceProof.HeaderName, host.PresenceToken);
        await ws.ConnectAsync(TalkUri(host, conversation), ct);
        return ws;
    }

    private static Task SendEventAsync(ClientWebSocket ws, TalkEvent ev, CancellationToken ct)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(ev, TalkJson.Default.TalkEvent);
        return ws.SendAsync(json, WebSocketMessageType.Text, endOfMessage: true, ct);
    }

    private static async Task<List<object>> ReadUntilAsync(ClientWebSocket ws, Func<object, bool> stop, CancellationToken ct)
    {
        var frames = new List<object>();
        var buffer = new byte[16 * 1024];
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));

        while (true)
        {
            var (type, payload) = await ReceiveMessageAsync(ws, buffer, timeout.Token);
            if (type == WebSocketMessageType.Close)
            {
                break;
            }

            object item = type == WebSocketMessageType.Binary
                ? payload
                : JsonSerializer.Deserialize(payload, TalkJson.Default.TalkEvent)!;
            frames.Add(item);
            if (stop(item))
            {
                break;
            }
        }

        return frames;
    }

    private static async Task<(List<object> Frames, WebSocketCloseStatus? CloseStatus)> ReadUntilClosedAsync(ClientWebSocket ws, CancellationToken ct)
    {
        var frames = new List<object>();
        var buffer = new byte[16 * 1024];
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));

        while (true)
        {
            var (type, payload) = await ReceiveMessageAsync(ws, buffer, timeout.Token);
            if (type == WebSocketMessageType.Close)
            {
                return (frames, ws.CloseStatus);
            }

            object item = type == WebSocketMessageType.Binary
                ? payload
                : JsonSerializer.Deserialize(payload, TalkJson.Default.TalkEvent)!;
            frames.Add(item);
        }
    }

    private static async Task<(WebSocketMessageType Type, byte[] Payload)> ReceiveMessageAsync(
        ClientWebSocket ws,
        byte[] buffer,
        CancellationToken ct)
    {
        using var ms = new MemoryStream();
        while (true)
        {
            var result = await ws.ReceiveAsync(buffer, ct);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                return (WebSocketMessageType.Close, []);
            }

            ms.Write(buffer, 0, result.Count);
            if (result.EndOfMessage)
            {
                return (result.MessageType, ms.ToArray());
            }
        }
    }

    private static async Task<ConversationView> ReadOwnerConversationAsync(VoiceHostHarness host, string brainId, ConversationId conversation)
    {
        var edge = host.Services.GetRequiredService<EdgeAuthority>();
        using var scope = edge.Enter(edge.Person("owner", "owner", new BrainId(brainId)));
        var proxies = host.Services.GetRequiredService<INeuronProxies>();
        var conv = proxies.Get<IConversation>(new NeuronId(new BrainId(brainId), IConversation.Type, IConversation.KeyOf(conversation)));
        return await conv.Read();
    }

    private sealed class ScriptedRealtimeClient(
        Action<ScriptedRealtimeSession>? onFirstAudio = null,
        Action<ScriptedRealtimeSession, RealtimeClientMessage>? onClientMessage = null) : IRealtimeClient
    {
        private long _receivedAudioBytes;

        public long ReceivedAudioBytes => Interlocked.Read(ref _receivedAudioBytes);
        public RealtimeSessionOptions? LastOptions { get; private set; }

        public Task<IRealtimeClientSession> CreateSessionAsync(
            RealtimeSessionOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            LastOptions = options;
            IRealtimeClientSession session = new ScriptedRealtimeSession(this, options, onFirstAudio, onClientMessage);
            return Task.FromResult(session);
        }

        internal void AddAudioBytes(int count) => Interlocked.Add(ref _receivedAudioBytes, count);

        public object? GetService(Type serviceType, object? serviceKey = null)
            => serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;

        public void Dispose() { }
    }

    private sealed class ScriptedRealtimeSession(
        ScriptedRealtimeClient owner,
        RealtimeSessionOptions? options,
        Action<ScriptedRealtimeSession>? onFirstAudio,
        Action<ScriptedRealtimeSession, RealtimeClientMessage>? onClientMessage) : IRealtimeClientSession
    {
        private readonly Channel<RealtimeServerMessage> _channel = Channel.CreateUnbounded<RealtimeServerMessage>();
        private int _triggered;

        public RealtimeSessionOptions? Options => options;

        public void Emit(RealtimeServerMessage message) => _channel.Writer.TryWrite(message);

        public Task SendAsync(RealtimeClientMessage message, CancellationToken cancellationToken = default)
        {
            if (message is InputAudioBufferAppendRealtimeClientMessage append)
            {
                owner.AddAudioBytes(append.Content.Data.Length);
                if (Interlocked.Exchange(ref _triggered, 1) == 0)
                {
                    onFirstAudio?.Invoke(this);
                }
            }

            onClientMessage?.Invoke(this, message);
            return Task.CompletedTask;
        }

        public async IAsyncEnumerable<RealtimeServerMessage> GetStreamingResponseAsync(
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await foreach (var message in _channel.Reader.ReadAllAsync(cancellationToken))
            {
                yield return message;
            }
        }

        public object? GetService(Type serviceType, object? serviceKey = null)
            => serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;

        public ValueTask DisposeAsync()
        {
            _channel.Writer.TryComplete();
            return ValueTask.CompletedTask;
        }
    }
}
