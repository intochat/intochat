// Consolidated by IntoChat OS v1.6 Slice 10.

// Source: Application/CallArchiveGateway.cs
namespace IntoChat.Software.Calls.Application
{
    using IntoChat.Software.Calls.Contracts;
    using IntoChat.Access;
    using IntoChat.Sdk.Identity;
    using IntoChat.Sdk.Identity.Access;
    using IntoChat.Sdk.Identity.Friends;

    internal sealed class CallArchiveGateway(
        INeuronProxies brains,
        ICallerAmbient? callers = null,
        CallerAuthority? edge = null)
    {
        public async Task SaveHostedAsync(
            BrainId host,
            CallRecordDto record,
            CallShareDto[] shares,
            CancellationToken ct)
        {
            Require(host);
            await Proxy(host).SaveHostedAsync(record, shares, ct).ConfigureAwait(false);
        }

        public async Task<CallShareDto[]> PendingAsync(BrainId host, BrainId participant, CancellationToken ct)
        {
            Require(participant);
            using var scope = EnterHost(host);
            return await Proxy(host).PendingForAsync(participant, ct).ConfigureAwait(false);
        }

        public async Task<CallRecordDto?> ReadSharedAsync(
            BrainId host,
            string callId,
            BrainId participant,
            CancellationToken ct)
        {
            Require(participant);
            using var scope = EnterHost(host);
            return await Proxy(host).ReadForAsync(callId, participant, ct).ConfigureAwait(false);
        }

        public async Task MarkDeliveredAsync(
            BrainId host,
            string shareId,
            BrainId participant,
            CancellationToken ct)
        {
            Require(participant);
            using var scope = EnterHost(host);
            await Proxy(host).MarkDeliveredAsync(shareId, ct).ConfigureAwait(false);
        }

        public async Task ImportLocalAsync(BrainId brain, CallRecordDto record, CancellationToken ct)
        {
            Require(brain);
            await Proxy(brain).ImportAsync(record, ct).ConfigureAwait(false);
        }

        public async Task<CallRecordDto?> ReadLocalAsync(BrainId brain, string callId, CancellationToken ct)
        {
            Require(brain);
            return await Proxy(brain).ReadAsync(callId, ct).ConfigureAwait(false);
        }

        public async Task<CallArchiveItem[]> ListLocalAsync(BrainId brain, int take, CancellationToken ct)
        {
            Require(brain);
            return await Proxy(brain).ListAsync(take, ct).ConfigureAwait(false);
        }

        private ICallArchive Proxy(BrainId brain) => brains.Get<ICallArchive>(ICallArchive.IdOf(brain));

        private void Require(BrainId brain)
        {
            var caller = callers?.Current
                ?? throw new UnauthorizedAccessException("The call archive needs a stamped caller.");
            if (!string.Equals(caller.Brain.Value, brain.Value, StringComparison.Ordinal))
            {
                throw new UnauthorizedAccessException(
                    $"Call archive '{brain.Value}' is not reachable by '{caller.Brain.Value}'.");
            }
        }

        private IDisposable? EnterHost(BrainId host)
            => edge is not null && callers?.Current is { } current && current.Brain != host
                ? edge.Enter(edge.Module(ICallArchive.Type, host))
                : null;
    }
}

// Source: Application/CallArchiveSync.cs
namespace IntoChat.Software.Calls.Application
{
    using Microsoft.Extensions.Logging;

    internal sealed record CallArchiveSyncResult(int Imported);

    internal sealed partial class CallArchiveSync(
        CallArchiveGateway archive,
        CallMemoryIndexer memory,
        ILogger<CallArchiveSync> logger)
    {
        public async Task<CallArchiveSyncResult> SyncAsync(
            BrainId me,
            string account,
            IReadOnlyList<BrainId> hosts,
            CancellationToken ct)
        {
            var imported = 0;
            foreach (var host in hosts.Where(host => host != me).Distinct())
            {
                try
                {
                    imported += await SyncHostSharesAsync(host, me, account, ct).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    LogSyncFailed(logger, ex, host.Value, me.Value);
                }
            }

            return new CallArchiveSyncResult(imported);
        }

        private async Task<int> SyncHostSharesAsync(BrainId host, BrainId me, string account, CancellationToken ct)
        {
            var imported = 0;
            var pending = await archive.PendingAsync(host, me, ct).ConfigureAwait(false);
            foreach (var share in pending)
            {
                var record = await archive.ReadSharedAsync(host, share.CallId, me, ct).ConfigureAwait(false);
                if (record is null) { continue; }

                if (await archive.ReadLocalAsync(me, record.CallId, ct).ConfigureAwait(false) is null)
                {
                    await archive.ImportLocalAsync(me, record, ct).ConfigureAwait(false);
                    await memory.IndexAsync(me, account, record, ct).ConfigureAwait(false);
                }

                await archive.MarkDeliveredAsync(host, share.ShareId, me, ct).ConfigureAwait(false);
                imported++;
            }

            return imported;
        }

        [LoggerMessage(Level = LogLevel.Warning, Message = "Call archive sync from brain {HostBrain} into {BrainId} failed.")]
        private static partial void LogSyncFailed(ILogger logger, Exception error, string hostBrain, string brainId);
    }
}

// Source: Application/CallMemoryIndexer.cs
namespace IntoChat.Software.Calls.Application
{
    using IntoChat.Software.Calls.Contracts;
    using IntoChat.Sdk.Memory;
    using Microsoft.Extensions.Logging;

    internal sealed partial class CallMemoryIndexer(INeuronProxies brains, ILogger<CallMemoryIndexer> logger)
    {
        public async Task IndexAsync(
            BrainId brain,
            string ownerAccount,
            CallRecordDto record,
            CancellationToken ct)
        {
            _ = ownerAccount;
            if (record.Transcript.Length == 0) { return; }

            try
            {
                var memory = brains.Get<IBrainMemory>(
                    new NeuronId(brain, IBrainMemory.NeuronType, IBrainMemory.DefaultKey));
                var title = string.IsNullOrWhiteSpace(record.Summary) ? $"Call · {record.ConversationId}" : record.Summary!;
                var sections = new List<string>();
                if (!string.IsNullOrWhiteSpace(record.SummaryProse))
                {
                    sections.Add($"Summary: {record.SummaryProse}");
                }
                if (record.KeyDecisions is { Length: > 0 })
                {
                    sections.Add("Key Decisions:\n" + string.Join("\n", record.KeyDecisions.Select(static d => $"- {d}")));
                }
                if (record.ActionItems is { Length: > 0 })
                {
                    sections.Add("Action Items:\n" + string.Join("\n", record.ActionItems.Select(static a => $"- [ ] {a}")));
                }
                sections.Add("Transcript:\n" + string.Join("\n", record.Transcript.Select(static l => $"{l.Speaker}: {l.Text}")));
                var body = string.Join("\n\n", sections);
                await memory.RememberFactOrRule(title, body, kind: "episode", scope: "owner", importance: 6, ct: ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogIndexFailed(logger, ex, brain.Value, record.CallId);
            }
        }

        [LoggerMessage(Level = LogLevel.Warning, Message = "Call episode memory indexing failed for brain {BrainId}, call {CallId}.")]
        private static partial void LogIndexFailed(ILogger logger, Exception error, string brainId, string callId);
    }
}

// Source: Application/CallPorts.cs
namespace IntoChat.Software.Calls.Application
{
    using CallTranscriptLine = IntoChat.Software.Calls.Contracts.CallTranscriptLine;
    using IntoChat.Software.Calls.Contracts;
    using IntoChat.Software.Calls.Infrastructure.Voice;
    using IntoChat.Software.Calls.Domain;

    internal sealed record AgentDispatchResult(bool Dispatched, string? Error = null);

    internal sealed record CallVoicePreferences(
        string? ModelId = null,
        string? Voice = null,
        bool CaptionsOnly = false);

    internal sealed record CallAgentDispatchOptions(
        string? ModelId = null,
        string? Voice = null,
        bool VideoEnabled = false);

    internal interface IInoCallAgentHost
    {
        Task<AgentDispatchResult> EnsureJoinedAsync(
            BrainId hostBrain,
            CallId roomId,
            string conversationId,
            bool videoEnabled,
            CallVoicePreferences? voicePreferences,
            CancellationToken ct = default);

        Task LeaveAsync(CallId roomId, CancellationToken ct = default);

        Task<AgentDispatchResult> SummonAsync(
            BrainId hostBrain,
            CallId roomId,
            string conversationId,
            bool videoEnabled,
            CancellationToken ct = default);
    }

    internal sealed record RoomJoinToken(
        string ServerUrl,
        string Token,
        string RoomName,
        string ParticipantIdentity,
        bool AgentDispatched = false,
        string? AgentDispatchError = null,
        string? HostBrain = null,
        string? ConversationBrain = null,
        bool CanSummonIno = false);

    internal sealed record CallInviteTicket(
        string RoomId,
        string InviteCode,
        string JoinPath,
        DateTimeOffset ExpiresAtUtc);

    internal sealed record CallRoomStatus(
        string RoomId,
        string ConversationId,
        int HumanCount,
        bool IsActive,
        IReadOnlyList<string> ParticipantNames,
        bool IncludeIno = true,
        bool AgentDispatched = false,
        string? AgentDispatchError = null,
        bool VideoEnabled = false,
        string? HostBrain = null);

    internal enum CallTransportKind
    {
        MeshDirect,
        CloudRtc,
        LocalLiveKit,
    }

    internal interface ICallTransport
    {
        CallTransportKind Kind => CallTransportKind.LocalLiveKit;
        bool IsConfigured => true;
        Task<RoomJoinToken> ConnectAsync(CallId roomId, Participant participant, CancellationToken ct);
        Task<AgentDispatchResult> DispatchAgentAsync(CallId roomId, string brainId, string conversationId, CancellationToken ct);

        Task<AgentDispatchResult> DispatchAgentAsync(
            CallId roomId,
            string brainId,
            string conversationId,
            CallAgentDispatchOptions? options,
            CancellationToken ct)
            => DispatchAgentAsync(roomId, brainId, conversationId, ct);
    }

    internal interface ICallTransportResolver
    {
        bool IsConfigured { get; }
        ICallTransport Resolve(CallTransportKind? preferred = null);
    }

    internal interface IMediaRoomPort : ICallTransport
    {
        Task<RoomJoinToken> IssueJoinTokenAsync(CallId roomId, Participant participant, CancellationToken ct);

        Task<RoomJoinToken> ICallTransport.ConnectAsync(CallId roomId, Participant participant, CancellationToken ct)
            => IssueJoinTokenAsync(roomId, participant, ct);
    }
}

// Source: Application/CallPrompt.cs
namespace IntoChat.Software.Calls.Application
{
    using CallTranscriptLine = IntoChat.Software.Calls.Contracts.CallTranscriptLine;
    using IntoChat.Software.Calls.Contracts;
    using IntoChat.Software.Calls.Infrastructure.Voice;

    internal static class CallPrompt
    {
        public static string Format(
            IReadOnlyList<CallTranscriptLine> history,
            string currentTurnId,
            string speakerName,
            string text,
            bool includeActions,
            int maxLines = 10)
        {
            ArgumentNullException.ThrowIfNull(history);

            var recent = history
                .Where(static l => l.IsFinal && !string.IsNullOrWhiteSpace(l.Text))
                .Where(l => !string.Equals(l.TurnId, currentTurnId, StringComparison.Ordinal))
                .TakeLast(Math.Max(1, maxLines))
                .Select(static l => $"[{l.Speaker}]: {l.Text}")
                .ToArray();

            var header = recent.Length == 0
                ? string.Empty
                : "Recent conversation in this call:\n" + string.Join('\n', recent) + "\n\n";

            var action = includeActions
                ? " If the request needs an OS action (for example checking the CRM, calendar, or tasks), use run_brain_turn instead of guessing."
                : " Answer conversationally; private owner tools are not available for this speaker.";

            return header
                + $"{speakerName} is addressing you now: \"{text}\"\n"
                + "Answer in the call." + action;
        }
    }
}

// Source: Application/CallRecordRecorder.cs
namespace IntoChat.Software.Calls.Application
{
    using CallTranscriptLine = IntoChat.Software.Calls.Contracts.CallTranscriptLine;
    using IntoChat.Software.Calls.Contracts;
    using IntoChat.Software.Calls.Infrastructure.Voice;
    using IntoChat.Access;
    using IntoChat.Sdk.Identity;
    using IntoChat.Sdk.Identity.Access;
    using IntoChat.Sdk.Identity.Friends;
    using Microsoft.Extensions.Logging;

    internal sealed partial class CallRecordRecorder(
        CallArchiveGateway archive,
        CallMemoryIndexer memory,
        TimeProvider clock,
        ILogger<CallRecordRecorder> logger,
        CallerAuthority? edge = null)
    {
        public async Task<CallRecordDto?> RecordAsync(
            BrainId host, string callId, string conversationId, string media, DateTimeOffset startedAt, DateTimeOffset endedAt,
            CallRecordParticipantDto[] participants, CallTranscriptLine[] transcript, string? summary, string hostAccount, CancellationToken ct,
            string? summaryProse = null, string[]? keyDecisions = null, string[]? actionItems = null, string[]? toolsUsed = null)
        {
            if (transcript.Length == 0) { return null; }

            var record = new CallRecordDto(
                callId, host.Value, conversationId, startedAt, endedAt, media, participants, transcript, summary,
                summaryProse, keyDecisions, actionItems, toolsUsed);
            try
            {
                var shares = CallShares.For(record, clock);
                await archive.SaveHostedAsync(host, record, shares, ct).ConfigureAwait(false);
                await memory.IndexAsync(host, hostAccount, record, ct).ConfigureAwait(false);
                await FanOutSharesAsync(host, record, shares, ct).ConfigureAwait(false);
                return record;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogRecordFailed(logger, ex, callId, host.Value);
                return null;
            }
        }

        private async Task FanOutSharesAsync(BrainId host, CallRecordDto record, CallShareDto[] shares, CancellationToken ct)
        {
            if (edge is null || shares.Length == 0) { return; }

            foreach (var share in shares)
            {
                if (!BrainId.IsValid(share.ToBrain)) { continue; }
                var participantBrain = new BrainId(share.ToBrain);
                try
                {
                    using (edge.Enter(edge.Module("ino", participantBrain)))
                    {
                        if (await archive.ReadLocalAsync(participantBrain, record.CallId, ct).ConfigureAwait(false) is null)
                        {
                            await archive.ImportLocalAsync(participantBrain, record, ct).ConfigureAwait(false);
                            await memory.IndexAsync(participantBrain, share.ToAccount, record, ct).ConfigureAwait(false);
                        }
                        await archive.MarkDeliveredAsync(host, share.ShareId, participantBrain, ct).ConfigureAwait(false);
                    }
                }
                catch (Exception fanoutEx) when (fanoutEx is not OperationCanceledException)
                {
                    LogShareDeliveryDeferred(logger, fanoutEx, share.ToBrain);
                }
            }
        }

        [LoggerMessage(Level = LogLevel.Warning, Message = "Deferred call share delivery for participant brain {ParticipantBrain} (pending pull).")]
        private static partial void LogShareDeliveryDeferred(ILogger logger, Exception error, string participantBrain);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Recording call {CallId} in brain {BrainId} failed.")]
        private static partial void LogRecordFailed(ILogger logger, Exception error, string callId, string brainId);
    }
}

// Source: Application/CallShares.cs
namespace IntoChat.Software.Calls.Application
{
    using IntoChat.Software.Calls.Contracts;

    internal static class CallShares
    {
        public static CallShareDto[] For(CallRecordDto record, TimeProvider clock)
        {
            ArgumentNullException.ThrowIfNull(record);

            return
            [
                .. record.Participants
                .Where(static p => p.IsRegistered)
                .Where(static p => !string.Equals(p.Role, CallRecordParticipantDto.RoleGuest, StringComparison.Ordinal))
                .Where(p => !string.Equals(p.BrainId, record.HostBrain, StringComparison.Ordinal))
                .Select(p => new CallShareDto(
                    ShareId: Guid.NewGuid().ToString("N"),
                    CallId: record.CallId,
                    HostBrain: record.HostBrain,
                    ToBrain: p.BrainId,
                    ToAccount: p.Account ?? p.BrainId,
                    CreatedAt: clock.GetUtcNow())),
        ];
        }
    }
}

// Source: Application/CallTranscriptPorts.cs
namespace IntoChat.Software.Calls.Application
{
    using IntoChat.Software.Calls.Domain;

    internal interface ICallTranscriptWriter
    {
        Task WriteAsync(TranscriptSegment segment, CancellationToken ct);
    }
}

// Source: Application/InoCursorSignals.cs
namespace IntoChat.Software.Calls.Application
{
    using IntoChat.Software.Calls.Infrastructure.Wire;
    using System.Net.WebSockets;
    using System.Text;
    using System.Text.Json.Serialization;
    using IntoChat.Access;
    using IntoChat.Sdk.Identity;
    using IntoChat.Sdk.Identity.Access;
    using IntoChat.Sdk.Identity.Friends;
    using IntoChat.Sdk.Storage;
    using IntoChat.Sdk.AI.Media;

    internal sealed record InoCursorPacket(
        [property: JsonPropertyName("type")] string Type,
        [property: JsonPropertyName("nx")] double Nx,
        [property: JsonPropertyName("ny")] double Ny,
        [property: JsonPropertyName("actionId")] string? ActionId = null,
        [property: JsonPropertyName("label")] string? Label = null);

    internal sealed record InoActionDecisionPacket(
        [property: JsonPropertyName("type")] string Type,
        [property: JsonPropertyName("actionId")] string ActionId,
        [property: JsonPropertyName("approved")] bool Approved);

    internal static class InoCursorProtocol
    {
        public const string CollabTopic = "intochat.collab";

        public static byte[] EncodeCursor(double nx, double ny)
            => Encoding.UTF8.GetBytes(JsonSerializer.Serialize(
                new InoCursorPacket("cursor", Math.Clamp(nx, 0.0, 1.0), Math.Clamp(ny, 0.0, 1.0)),
                PluginsMediaJsonContext.Default.InoCursorPacket));

        public static byte[] EncodePing(double nx, double ny)
            => Encoding.UTF8.GetBytes(JsonSerializer.Serialize(
                new InoCursorPacket("ping", Math.Clamp(nx, 0.0, 1.0), Math.Clamp(ny, 0.0, 1.0)),
                PluginsMediaJsonContext.Default.InoCursorPacket));

        public static byte[] EncodeActionProposal(string actionId, string label, double nx, double ny)
            => Encoding.UTF8.GetBytes(JsonSerializer.Serialize(
                new InoCursorPacket("ino_action_proposal", Math.Clamp(nx, 0.0, 1.0), Math.Clamp(ny, 0.0, 1.0), actionId, label),
                PluginsMediaJsonContext.Default.InoCursorPacket));

        public static InoActionDecisionPacket? TryDecodeDecision(ReadOnlySpan<byte> payload)
        {
            try
            {
                var packet = JsonSerializer.Deserialize(payload, PluginsMediaJsonContext.Default.InoActionDecisionPacket);
                return packet is not null && string.Equals(packet.Type, "ino_action_decision", StringComparison.Ordinal)
                    ? packet
                    : null;
            }
            catch (JsonException) { return null; }
        }

        public static Task<InoActionDecisionPacket> EvaluateProposalPolicyAsync(
            InoCursorPacket proposal,
            Caller? caller,
            WritePlan? pendingWritePlan,
            bool userApproved)
        {
            ArgumentNullException.ThrowIfNull(proposal);
            var actionId = proposal.ActionId ?? string.Empty;
            if (!userApproved || (pendingWritePlan?.RequiresPerson == true && (caller is null || !caller.IsPersonInPerson(caller.Brain))))
            {
                return Task.FromResult(new InoActionDecisionPacket("ino_action_decision", actionId, false));
            }
            return Task.FromResult(new InoActionDecisionPacket("ino_action_decision", actionId, true));
        }
    }

    internal sealed class CloudSkyDiveClientSession : IAsyncDisposable
    {
        private readonly ClientWebSocket _ws = new();

        public async Task ConnectAsync(Uri skyDiveWsUri, string computeEntitlementToken, CancellationToken ct)
        {
            ArgumentNullException.ThrowIfNull(skyDiveWsUri);
            ArgumentException.ThrowIfNullOrWhiteSpace(computeEntitlementToken);
            _ws.Options.SetRequestHeader("Authorization", $"Bearer {computeEntitlementToken.Trim()}");
            await _ws.ConnectAsync(skyDiveWsUri, ct).ConfigureAwait(false);
        }

        public async Task<InoCursorPacket?> RequestActionProposalAsync(string hint, CancellationToken ct)
        {
            var frameJson = BuildJsonObject("frame", "hint", hint);
            await _ws.SendAsync(Encoding.UTF8.GetBytes(frameJson), WebSocketMessageType.Text, true, ct).ConfigureAwait(false);
            var raw = await ReceiveTextAsync(ct).ConfigureAwait(false);
            return raw is null ? null : TryDecodeCursorPacket(raw);
        }

        public Task SendDecisionAsync(InoActionDecisionPacket decision, CancellationToken ct)
        {
            ArgumentNullException.ThrowIfNull(decision);
            var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(decision, PluginsMediaJsonContext.Default.InoActionDecisionPacket));
            return _ws.SendAsync(bytes, WebSocketMessageType.Text, true, ct);
        }

        public async Task<InoActionDecisionPacket> SendDecisionAsync(
            InoCursorPacket proposal,
            Caller? caller,
            WritePlan? pendingWritePlan,
            bool userApproved,
            CancellationToken ct)
        {
            var decision = await InoCursorProtocol.EvaluateProposalPolicyAsync(
                proposal, caller, pendingWritePlan, userApproved).ConfigureAwait(false);
            await SendDecisionAsync(decision, ct).ConfigureAwait(false);
            return decision;
        }

        public Task SendBargeInCancelAsync(CancellationToken ct)
            => _ws.SendAsync(Encoding.UTF8.GetBytes("{\"type\":\"barge_in\"}"), WebSocketMessageType.Text, true, ct);

        public async ValueTask DisposeAsync()
        {
            try { if (_ws.State == WebSocketState.Open) { await _ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", CancellationToken.None).ConfigureAwait(false); } }
            catch (WebSocketException ex) { _ = ex; }
            _ws.Dispose();
        }

        private async Task<string?> ReceiveTextAsync(CancellationToken ct)
        {
            var buf = new byte[64 * 1024];
            var res = await _ws.ReceiveAsync(buf, ct).ConfigureAwait(false);
            return res.MessageType == WebSocketMessageType.Text && res.Count > 0 ? Encoding.UTF8.GetString(buf, 0, res.Count) : null;
        }

        private static InoCursorPacket? TryDecodeCursorPacket(string json)
        {
            try { return JsonSerializer.Deserialize(json, PluginsMediaJsonContext.Default.InoCursorPacket); }
            catch (JsonException) { return null; }
        }

        private static string BuildJsonObject(string type, string key, string value)
        {
            using var ms = new MemoryStream();
            using (var w = new Utf8JsonWriter(ms))
            {
                w.WriteStartObject();
                w.WriteString("type", type);
                w.WriteString(key, value);
                w.WriteEndObject();
            }
            return Encoding.UTF8.GetString(ms.ToArray());
        }
    }
}

// Source: Application/JoinCallHandler.cs
namespace IntoChat.Software.Calls.Application
{
    using CallTranscriptLine = IntoChat.Software.Calls.Contracts.CallTranscriptLine;
    using IntoChat.Software.Calls.Contracts;
    using IntoChat.Software.Calls.Infrastructure.Voice;
    using IntoChat.Software.Calls.Domain;
    using Microsoft.Extensions.Configuration;
    using Microsoft.Extensions.Logging;

    internal sealed partial class JoinCallHandler(
        INeuronProxies brains,
        ICallTransport transport,
        IInoCallAgentHost? agentHost = null,
        CallArchiveSync? archiveSync = null,
        IConfiguration? configuration = null,
        ILogger<JoinCallHandler>? logger = null)
    {
        private ICallRoom RoomProxy(BrainId hostBrain, CallId callId) => brains.Get<ICallRoom>(ICallRoom.IdOf(hostBrain, callId.Value));

        public async Task<RoomJoinToken> HandleAsync(
            CallId callId, string conversationId, Participant human, CancellationToken ct,
            bool? includeIno = null, string? brainId = null, BrainId? hostBrain = null, string? modelId = null, string? voice = null)
        {
            var resolvedHost = ResolveBrain(hostBrain, brainId);
            var callerBrain = ParseBrainOrDefault(brainId, resolvedHost);
            var joined = await RoomProxy(resolvedHost, callId).JoinAsync(
                conversationId, human.Id.Value, human.DisplayName, human.Kind == ParticipantKind.Human, includeIno, inviteCode: null, ct).ConfigureAwait(false);
            var room = joined.Snapshot;
            var wasEmpty = joined.WasEmpty;
            var isHostJoin = callerBrain == resolvedHost;
            var (dispatched, dispatchError) = await MaybeDispatchOnJoinAsync(
                isHostJoin, wasEmpty, room, resolvedHost, callId, conversationId, modelId, voice, ct).ConfigureAwait(false);
            var token = await transport.ConnectAsync(callId, human, ct).ConfigureAwait(false);
            if (archiveSync is not null && !isHostJoin)
            {
                await TrySyncArchiveAsync(archiveSync, logger, callerBrain, callerBrain.Value, resolvedHost, ct).ConfigureAwait(false);
            }

            return token with { AgentDispatched = dispatched, AgentDispatchError = dispatchError, HostBrain = resolvedHost.Value, CanSummonIno = true };
        }

        public async Task<AgentDispatchResult> SummonInoAsync(BrainId hostBrain, CallId callId, CancellationToken ct)
        {
            var proxy = RoomProxy(hostBrain, callId);
            var room = await proxy.IncludeInoAsync(ct).ConfigureAwait(false);
            if (agentHost is null)
            {
                return new AgentDispatchResult(Dispatched: false, Error: "The in-process assistant host is not available.");
            }

            var dispatch = await agentHost.SummonAsync(
                hostBrain, callId, room.ConversationId, room.Media == CallMediaKind.Video, ct).ConfigureAwait(false);
            await proxy.MarkAgentDispatchedAsync(dispatch.Dispatched, dispatch.Error, ct).ConfigureAwait(false);
            return dispatch;
        }

        public async Task LeaveAsync(CallId callId, ParticipantId participantId, CancellationToken ct, BrainId? hostBrain = null)
        {
            var resolvedHost = hostBrain ?? new BrainId(IntoChatOSNames.DefaultOwnerBrainId);
            var proxy = RoomProxy(resolvedHost, callId);
            await proxy.LeaveAsync(participantId.Value, ct).ConfigureAwait(false);
            if (agentHost is not null)
            {
                var updated = await proxy.GetSnapshotAsync(ct).ConfigureAwait(false);
                if (updated is null || updated.HumanCount == 0)
                {
                    await agentHost.LeaveAsync(callId, ct).ConfigureAwait(false);
                }
            }
        }

        public async Task<CallRoomStatus?> GetRoomStatusAsync(CallId callId, CancellationToken ct, BrainId? hostBrain = null)
        {
            var resolvedHost = hostBrain ?? new BrainId(IntoChatOSNames.DefaultOwnerBrainId);
            var room = await RoomProxy(resolvedHost, callId).GetSnapshotAsync(ct).ConfigureAwait(false);
            return room is null ? null : Status(room);
        }

        public Task<CallTranscriptLine[]> ReadTranscriptAsync(CallId callId, CancellationToken ct, BrainId? hostBrain = null)
            => RoomProxy(hostBrain ?? new BrainId(IntoChatOSNames.DefaultOwnerBrainId), callId).ReadTranscriptAsync(ct: ct);

        public Task<CallInviteTicket> CreateInviteAsync(
            CallId callId,
            string conversationId,
            TimeSpan ttl,
            CancellationToken ct,
            BrainId? hostBrain = null)
            => JoinCallInviteOperations.CreateInviteAsync(
                brains, configuration, callId, conversationId, ttl, hostBrain ?? new BrainId(IntoChatOSNames.DefaultOwnerBrainId), ct);

        public Task<RoomJoinToken?> JoinByInviteAsync(
            string inviteCode,
            string displayName,
            CancellationToken ct,
            ParticipantId? authenticatedParticipantId = null)
            => JoinCallInviteOperations.JoinByInviteAsync(
                brains, transport, agentHost, inviteCode, displayName, authenticatedParticipantId,
                (host, roomId, convId, video, token) => JoinInoAgentAsync(host, roomId, convId, video, null, null, false, token),
                SyncGuestArchiveAsync,
                ct);

        private async Task<(bool Dispatched, string? Error)> MaybeDispatchOnJoinAsync(
            bool isHostJoin,
            bool wasEmpty,
            CallRoomSnapshot room,
            BrainId resolvedHost,
            CallId callId,
            string conversationId,
            string? modelId,
            string? voice,
            CancellationToken ct)
        {
            if (!isHostJoin || (!wasEmpty && room.AgentDispatched && !room.IncludeIno))
            {
                return (room.AgentDispatched, room.AgentDispatchError);
            }

            var dispatch = room.IncludeIno && agentHost is not null
                ? await agentHost.SummonAsync(resolvedHost, callId, conversationId, room.Media == CallMediaKind.Video, ct).ConfigureAwait(false)
                : await JoinInoAgentAsync(resolvedHost, callId, conversationId, room.Media == CallMediaKind.Video, modelId, voice, !room.IncludeIno, ct).ConfigureAwait(false);
            await RoomProxy(resolvedHost, callId).MarkAgentDispatchedAsync(dispatch.Dispatched, dispatch.Error, ct).ConfigureAwait(false);
            return (dispatch.Dispatched, dispatch.Error);
        }

        private Task SyncGuestArchiveAsync(ParticipantId? guestId, BrainId hostBrain, CancellationToken ct)
        {
            if (archiveSync is null || guestId is not { } guest || !BrainId.IsValid(guest.Value)
                || string.Equals(guest.Value, hostBrain.Value, StringComparison.Ordinal))
            {
                return Task.CompletedTask;
            }

            return TrySyncArchiveAsync(archiveSync, logger, new BrainId(guest.Value), guest.Value, hostBrain, ct);
        }

        private static BrainId ResolveBrain(BrainId? hostBrain, string? brainId)
            => hostBrain ?? ParseBrainOrDefault(brainId, new BrainId(IntoChatOSNames.DefaultOwnerBrainId));

        private static BrainId ParseBrainOrDefault(string? brainId, BrainId fallback)
            => !string.IsNullOrWhiteSpace(brainId) && BrainId.IsValid(brainId.Trim()) ? new BrainId(brainId.Trim()) : fallback;

        private static async Task TrySyncArchiveAsync(
            CallArchiveSync archiveSync,
            ILogger? logger,
            BrainId me,
            string account,
            BrainId host,
            CancellationToken ct)
        {
            try
            {
                await archiveSync.SyncAsync(me, account, [host], ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                if (logger is not null) { LogArchiveSyncFailed(logger, ex, me.Value); }
            }
        }

        private static CallRoomStatus Status(CallRoomSnapshot room) => new(
            RoomId: room.RoomId,
            ConversationId: room.ConversationId,
            HumanCount: room.HumanCount,
            IsActive: room.HumanCount > 0,
            ParticipantNames: [.. room.Participants.Select(static p => p.DisplayName)],
            IncludeIno: room.IncludeIno,
            AgentDispatched: room.AgentDispatched,
            AgentDispatchError: room.AgentDispatchError,
            VideoEnabled: room.Media == CallMediaKind.Video,
            HostBrain: room.HostBrain);

        private Task<AgentDispatchResult> JoinInoAgentAsync(
            BrainId hostBrain,
            CallId roomId,
            string conversationId,
            bool videoEnabled,
            string? modelId,
            string? voice,
            bool captionsOnly,
            CancellationToken ct)
        {
            if (agentHost is not null)
            {
                return agentHost.EnsureJoinedAsync(
                    hostBrain, roomId, conversationId, videoEnabled, new CallVoicePreferences(modelId, voice, CaptionsOnly: captionsOnly), ct);
            }

            if (captionsOnly) { return Task.FromResult(new AgentDispatchResult(Dispatched: false)); }
            return transport.DispatchAgentAsync(roomId, hostBrain.Value, conversationId, new CallAgentDispatchOptions(modelId, voice, videoEnabled), ct);
        }

        [LoggerMessage(Level = LogLevel.Debug, Message = "Call archive sync on join failed for brain {BrainId}.")]
        private static partial void LogArchiveSyncFailed(ILogger logger, Exception error, string brainId);
    }
}

// Source: Application/JoinCallInviteOperations.cs
namespace IntoChat.Software.Calls.Application
{
    using IntoChat.Software.Calls.Contracts;
    using System.Security.Cryptography;
    using IntoChat.Software.Calls.Domain;
    using Microsoft.Extensions.Configuration;

    internal static class JoinCallInviteOperations
    {
        internal static async Task<CallInviteTicket> CreateInviteAsync(
            INeuronProxies brains,
            IConfiguration? configuration,
            CallId callId,
            string conversationId,
            TimeSpan ttl,
            BrainId resolvedHost,
            CancellationToken ct,
            TimeProvider? clock = null)
        {
            var randomHex = Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();
            var code = CallInviteCode.Format(resolvedHost.Value, callId, randomHex);
            var expiresAt = (clock ?? TimeProvider.System).GetUtcNow().Add(ttl <= TimeSpan.Zero ? TimeSpan.FromHours(2) : ttl);
            var proxy = brains.Get<ICallRoom>(ICallRoom.IdOf(resolvedHost, callId.Value));
            var invite = await proxy.IssueInviteAsync(conversationId, code, expiresAt, ct).ConfigureAwait(false);
            return new CallInviteTicket(callId.Value, invite.Code, JoinPathFor(configuration, invite.Code), invite.ExpiresAtUtc);
        }

        internal static async Task<RoomJoinToken?> JoinByInviteAsync(
            INeuronProxies brains, ICallTransport transport, IInoCallAgentHost? agentHost, string inviteCode, string displayName,
            ParticipantId? authenticatedParticipantId, Func<BrainId, CallId, string, bool, CancellationToken, Task<AgentDispatchResult>> joinInoAgentAsync,
            Func<ParticipantId?, BrainId, CancellationToken, Task> syncGuestArchiveAsync, CancellationToken ct, TimeProvider? clock = null)
        {
            if (string.IsNullOrWhiteSpace(inviteCode)) { return null; }
            var trimmed = inviteCode.Trim();
            var (hostBrain, roomId) = ParseInviteTarget(trimmed);
            if (roomId == default) { return null; }

            var proxy = brains.Get<ICallRoom>(ICallRoom.IdOf(hostBrain, roomId.Value));
            var nowUtc = (clock ?? TimeProvider.System).GetUtcNow();
            if (!await proxy.IsInviteValidAsync(trimmed, nowUtc, ct).ConfigureAwait(false)) { return null; }
            var existing = await proxy.GetSnapshotAsync(ct).ConfigureAwait(false);
            if (existing is null) { return null; }

            var participantId = authenticatedParticipantId ?? ParticipantId.From($"guest-{Convert.ToHexString(RandomNumberGenerator.GetBytes(4)).ToLowerInvariant()}");
            var participant = new Participant(participantId, string.IsNullOrWhiteSpace(displayName) ? "Guest" : displayName.Trim(), ParticipantKind.Human);
            var joined = await proxy.JoinAsync(existing.ConversationId, participant.Id.Value, participant.DisplayName, isHuman: true, includeIno: null, inviteCode: trimmed, ct).ConfigureAwait(false);
            var (dispatched, dispatchError) = await MaybeDispatchInviteHostAsync(
                proxy, agentHost, authenticatedParticipantId, hostBrain, joined.Snapshot, joined.WasEmpty, joinInoAgentAsync, ct).ConfigureAwait(false);
            var token = await transport.ConnectAsync(CallId.From(joined.Snapshot.RoomId), participant, ct).ConfigureAwait(false);
            await syncGuestArchiveAsync(authenticatedParticipantId, hostBrain, ct).ConfigureAwait(false);
            return token with { AgentDispatched = dispatched, AgentDispatchError = dispatchError, HostBrain = hostBrain.Value, CanSummonIno = true };
        }

        private static async Task<(bool Dispatched, string? Error)> MaybeDispatchInviteHostAsync(
            ICallRoom proxy,
            IInoCallAgentHost? agentHost,
            ParticipantId? authenticatedParticipantId,
            BrainId hostBrain,
            CallRoomSnapshot room,
            bool wasEmpty,
            Func<BrainId, CallId, string, bool, CancellationToken, Task<AgentDispatchResult>> joinInoAgentAsync,
            CancellationToken ct)
        {
            var isHost = authenticatedParticipantId is { } auth && string.Equals(auth.Value, hostBrain.Value, StringComparison.Ordinal);
            if (!isHost || agentHost is null || (!wasEmpty && room.AgentDispatched))
            {
                return (room.AgentDispatched, room.AgentDispatchError);
            }

            var dispatch = await joinInoAgentAsync(
                hostBrain, CallId.From(room.RoomId), room.ConversationId, room.Media == CallMediaKind.Video, ct).ConfigureAwait(false);
            await proxy.MarkAgentDispatchedAsync(dispatch.Dispatched, dispatch.Error, ct).ConfigureAwait(false);
            return (dispatch.Dispatched, dispatch.Error);
        }

        private static (BrainId HostBrain, CallId RoomId) ParseInviteTarget(string trimmed)
        {
            if (CallInviteCode.TryParse(trimmed, out var parsedHost, out var parsedRoomId) && BrainId.IsValid(parsedHost))
            {
                return (new BrainId(parsedHost), parsedRoomId);
            }

            var dot = trimmed.LastIndexOf('.');
            return dot <= 0 ? (default, default) : (new BrainId(IntoChatOSNames.DefaultOwnerBrainId), CallId.From(trimmed[..dot]));
        }

        private static string JoinPathFor(IConfiguration? configuration, string code)
        {
            var relative = $"/join/{code}";
            var configured = configuration?["IntoChatOS:PublicUrl"]?.Trim();
            return string.IsNullOrWhiteSpace(configured) ? relative : $"{configured.TrimEnd('/')}{relative}";
        }
    }
}

// Source: Application/StartCallHandler.cs
namespace IntoChat.Software.Calls.Application
{
    using IntoChat.Sdk.AI.Agents;
    using IntoChat.Software.Calls.Infrastructure.Voice;
    using IntoChat.Access;
    using IntoChat.Sdk.Identity;
    using IntoChat.Sdk.Identity.Access;
    using IntoChat.Sdk.Identity.Friends;
    using IntoChat.Software.Calls.Domain;
    using IntoChat.Software.Calls.Infrastructure;
    using IntoChat.Software.Calls.Infrastructure.Media;
    using IntoChat.Software.Calls.Infrastructure.Wire;
    using IntoChat.Software.Calls.Presentation;
    using IntoChat.Sdk.AI;
    using IntoChat.Sdk.AI.Models;
    using IntoChat.Sdk.AI.Voice;
    using IntoChat.Sdk.Secrets;
    using Microsoft.Extensions.AI;
    using Microsoft.Extensions.Configuration;
    using Microsoft.Extensions.Logging;

    internal sealed partial class StartCallHandler(
        IVoiceClients voiceClients,
        TalkTicketStore tickets,
        IConfiguration configuration,
        INeuronProxies? brains = null,
        IMediaRoomPort? mediaRoom = null,
        ICredentialResolver? credentials = null,
        ILogger<StartCallHandler>? logger = null,
        ICallTransportResolver? transportResolver = null,
        ISecretVaultPort? secretVault = null)
    {
        private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(8);

        public async Task<VoiceReadiness> GetReadinessAsync(string brainId, CancellationToken ct)
        {
            var hear = await voiceClients.Hear(brainId, ct).ConfigureAwait(false);
            var dictationReady = hear.Client is not null;
            var (dictationReachable, dictationError) = await CheckDictationAsync(brainId, hear, ct).ConfigureAwait(false);
            hear.Client?.Dispose();

            var speak = await voiceClients.Speak(brainId, ct).ConfigureAwait(false);
            var localTalkReady = dictationReady && dictationReachable && speak.Client is not null;
            var localReason = ResolveLocalUnavailableReason(hear, dictationReady, dictationReachable, dictationError, speak);
            speak.Client?.Dispose();

            var (cloudReady, cloudReason) = await CheckCloudReadinessAsync(brainId, ct).ConfigureAwait(false);
            return new VoiceReadiness(
                cloudReady, localTalkReady, dictationReady, cloudReason, localReason, dictationReachable, dictationError);
        }

        public async Task<CallLaunchPlan> HandleAsync(
            Caller caller,
            string conversationId,
            VoiceModePreference preference,
            bool includeIno,
            string? roomId,
            CancellationToken ct,
            bool videoEnabled = false,
            BrainId? hostBrain = null)
        {
            var conversationBrain = hostBrain ?? caller.Brain;
            var isConversationHost = conversationBrain == caller.Brain;
            var peerTransportReady = (transportResolver?.IsConfigured ?? false)
                || (mediaRoom?.IsConfigured ?? !string.IsNullOrWhiteSpace(configuration[$"{LiveKitOptions.SectionName}:ServerUrl"]));

            if (ShouldUsePeerRoom(isConversationHost, preference, includeIno, videoEnabled, peerTransportReady))
            {
                return await StartPeerRoomAsync(
                    caller.Brain, conversationBrain, isConversationHost, conversationId, includeIno, roomId, videoEnabled, peerTransportReady, ct).ConfigureAwait(false);
            }

            var (localPlan, unavailableReason) = await TryStartLocalTalkAsync(caller, conversationId, ct).ConfigureAwait(false);
            return localPlan ?? CallLaunchPlan.Unavailable(
                !string.IsNullOrWhiteSpace(unavailableReason) ? unavailableReason : "No LiveKit media room or voice model is ready.");
        }

        private bool ShouldUsePeerRoom(
            bool isConversationHost,
            VoiceModePreference preference,
            bool includeIno,
            bool videoEnabled,
            bool liveKitConfigured)
        {
            var isSoloAssistantVoice = isConversationHost && includeIno && !videoEnabled
                && preference is VoiceModePreference.Auto or VoiceModePreference.LocalPipeline or VoiceModePreference.CloudWebRtc;
            if (isSoloAssistantVoice)
            {
                return false;
            }

            return !isConversationHost || preference == VoiceModePreference.PeerRoom || !includeIno || videoEnabled
                || (preference != VoiceModePreference.LocalPipeline && liveKitConfigured);
        }

        private async Task<CallLaunchPlan> StartPeerRoomAsync(
            BrainId callHost, BrainId conversationBrain, bool isConversationHost, string conversationId,
            bool includeIno, string? roomId, bool videoEnabled, bool liveKitConfigured, CancellationToken ct)
        {
            if (!liveKitConfigured)
            {
                return CallLaunchPlan.Unavailable("LiveKit media server is not configured for video or multi-participant calls.");
            }

            var resolvedRoom = string.IsNullOrWhiteSpace(roomId) ? CallId.Mint().Value : roomId.Trim();
            var agentConversationId = isConversationHost ? conversationId : resolvedRoom;
            if (brains is not null)
            {
                var room = brains.Get<IntoChat.Software.Calls.Contracts.ICallRoom>(IntoChat.Software.Calls.Contracts.ICallRoom.IdOf(callHost, resolvedRoom));
                var existing = await room.GetSnapshotAsync(ct).ConfigureAwait(false);
                if (existing is null || existing.HumanCount == 0)
                {
                    await room.ConfigureAsync(
                        agentConversationId, includeIno,
                        videoEnabled ? IntoChat.Software.Calls.Contracts.CallMediaKind.Video : IntoChat.Software.Calls.Contracts.CallMediaKind.Audio, ct).ConfigureAwait(false);
                }
            }

            return CallLaunchPlan.ForPeerRoom(resolvedRoom, includeIno, videoEnabled, callHost.Value, conversationBrain.Value);
        }

        private Task<(bool Reachable, string? Error)> CheckDictationAsync(
            string brainId,
            Voice<ISpeechToTextClient> hear,
            CancellationToken ct)
        {
            if (hear.Client is not { } hearClient)
            {
                return Task.FromResult<(bool, string?)>((false, hear.Unavailable ?? "No speech-to-text model (Hear) is ready."));
            }

            return ProbeDictationAsync(brainId, hearClient, hear.Model, ct);
        }

        private static string? ResolveLocalUnavailableReason(
            Voice<ISpeechToTextClient> hear,
            bool dictationReady,
            bool dictationReachable,
            string? dictationError,
            Voice<ITextToSpeechClient> speak)
        {
            if (!dictationReady) { return hear.Unavailable ?? "No speech-to-text model (Hear) is ready."; }
            if (!dictationReachable) { return $"Speech-to-text did not answer: {dictationError}"; }
            return speak.Client is null ? speak.Unavailable ?? "No text-to-speech model (Speak) is ready." : null;
        }

        private async Task<(bool Ready, string? Reason)> CheckCloudReadinessAsync(string brainId, CancellationToken ct)
        {
            var cloudReady = await HasCloudCredentialsAsync(brainId, ct).ConfigureAwait(false);

            string? cloudReason = cloudReady ? null : "Azure AI Foundry, OpenAI, or Gemini Realtime voice is not configured.";
            if (cloudReady && !string.IsNullOrWhiteSpace(configuration[$"{LiveKitOptions.SectionName}:ServerUrl"]))
            {
                var lk = new LiveKitOptions();
                configuration.GetSection(LiveKitOptions.SectionName).Bind(lk);
                try { lk.EnsureSecureCredentials(); }
                catch (InvalidOperationException ex) { return (false, ex.Message); }
            }

            return (cloudReady, cloudReason);
        }

        private async Task<bool> HasCloudCredentialsAsync(string brainId, CancellationToken ct)
        {
            if (credentials is not null)
            {
                if (await HasProviderKeyAsync(credentials, brainId, AiProvider.AzureFoundry, ct).ConfigureAwait(false)
                    || await HasProviderKeyAsync(credentials, brainId, AiProvider.OpenAI, ct).ConfigureAwait(false)
                    || await HasProviderKeyAsync(credentials, brainId, AiProvider.Google, ct).ConfigureAwait(false))
                {
                    return true;
                }
            }

            if (secretVault is not null)
            {
                try
                {
                    var found = await secretVault.Named("provider.openai.api_key", ct).ConfigureAwait(false);
                    if (found.Status == SecretVaultStatus.Ok && found.Secret is { } secretRef)
                    {
                        var resolved = await secretVault.Resolve(secretRef, ct).ConfigureAwait(false);
                        if (resolved.Status == SecretVaultStatus.Ok && !string.IsNullOrWhiteSpace(resolved.Value))
                        {
                            return true;
                        }
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    if (logger is not null) { LogCredentialReadinessWarning(logger, ex); }
                }
            }

            return false;
        }

        private async Task<(bool Reachable, string? Error)> ProbeDictationAsync(
            string brainId,
            ISpeechToTextClient client,
            ModelId? model,
            CancellationToken ct)
        {
            try
            {
                using var wav = Pcm16Wav.SilentProbe(16_000);
                await client.GetTextAsync(wav, new SpeechToTextOptions { ModelId = model?.Value }, ct)
                    .WaitAsync(ProbeTimeout, ct).ConfigureAwait(false);
                return (true, null);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                if (logger is not null) { LogDictationProbeFailed(logger, ex, brainId); }
                return (false, ex.Message);
            }
        }

        private async Task<bool> HasProviderKeyAsync(ICredentialResolver creds, string brainId, AiProvider provider, CancellationToken ct)
        {
            try
            {
                BrainId? brain = BrainId.IsValid(brainId) ? new BrainId(brainId) : null;
                return (await creds.ResolveAsync(brain, provider, ct).ConfigureAwait(false)).IsConfigured;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                if (logger is not null) { LogCredentialReadinessWarning(logger, ex); }
                return false;
            }
        }

        private async Task<(CallLaunchPlan? Plan, string? UnavailableReason)> TryStartLocalTalkAsync(Caller caller, string conversationId, CancellationToken ct)
        {
            var raw = string.IsNullOrWhiteSpace(conversationId) || string.Equals(conversationId.Trim(), "main", StringComparison.OrdinalIgnoreCase)
                ? ConversationId.New().Value
                : conversationId.Trim();
            if (!ConversationId.TryParse(raw, out var parsedConv))
            {
                parsedConv = ConversationId.New();
            }

            var talk = await voiceClients.Talk(caller.Brain.Value, parsedConv, ct).ConfigureAwait(false);
            if (talk.Client is null && talk.Cascaded is null) { return (null, talk.Unavailable); }

            talk.Client?.Dispose();
            talk.Cascaded?.Dispose();
            var (wsTicket, _) = tickets.Issue(caller, parsedConv);
            return (CallLaunchPlan.ForWebSocketTalk($"/ai/talk?conversation={Uri.EscapeDataString(parsedConv.Value)}&ticket={Uri.EscapeDataString(wsTicket)}"), null);
        }

        [LoggerMessage(Level = LogLevel.Warning, Message = "Speech-to-text readiness probe failed for brain {BrainId}.")]
        private static partial void LogDictationProbeFailed(ILogger logger, Exception error, string brainId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "checking voice provider credential readiness")]
        private static partial void LogCredentialReadinessWarning(ILogger logger, Exception error);
    }
}
