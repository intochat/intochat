using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Components;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using DigitalBrain.Units;
using IntoChat.OS.Host.Conversations;
using IntoChat.OS.Host.Primitives;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Attachments;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Identity.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ContractState = IntoChat.OS.Modules.Flutter.Conversations.ConversationState;

namespace IntoChat.OS.Modules.AI.Conversations;

internal sealed partial class ConversationSupport(
    IServiceProvider? services,
    INeuronContext context,
    DigitalBrain.IBrain brain,
    NeuronId id,
    ISecretRedactor? redactor,
    TimeProvider clock,
    ILogger logger)
{
    private const int MaxActivityPreviewCharacters = 256;
    private static readonly TimeSpan PresenceTtl = TimeSpan.FromMinutes(2);
    private SharedThreadAttachments? _attachments;

    public ISecretRedactor Redactor { get; } = redactor ?? (services is not null ? new SecretRedactor(services) : NoOpRedactor.Instance);
    public ConversationDefaults Defaults => services?.GetService<ConversationDefaults>() ?? ConversationDefaults.Generic;
    public string DefaultAgentId => Defaults.DefaultAgentId;
    public bool IsVirtualClock => !ReferenceEquals(context.Time, TimeProvider.System);
    public string Scope => BrainKey.ScopeOf(id.FullKey()) ?? id.Brain.Value;
    public IConversationMigrationService? MigrationService => services?.GetService<IConversationMigrationService>();
    public INeuronProxies? Proxies => services?.GetService<INeuronProxies>();
    public DigitalBrain.State.IBrainCasStore? CasStore => services?.GetService<DigitalBrain.State.IBrainCasStore>();

    public Memory.IPersonalMemory? PersonalMemory(BrainId targetBrain)
        => targetBrain == id.Brain
            ? brain.Get<Memory.IPersonalMemory>(Memory.IPersonalMemory.DefaultKey)
            : Proxies?.Get<Memory.IPersonalMemory>(new NeuronId(targetBrain, "ai.personal-memory", Memory.IPersonalMemory.DefaultKey));

    public SharedThreadAttachments Attachments(ConversationId convId)
        => _attachments ??= new(services!, context, id, convId, Mask, OwnModuleIfForeign, logger);

    public async Task<string> Mask(string? text)
        => string.IsNullOrEmpty(text) ? string.Empty : (await Redactor.Redact(text, CancellationToken.None)) ?? string.Empty;

    public ValueTask<int> TailLength() => Redactor.TailLength(CancellationToken.None);

    public static ConversationId ParseConvId(NeuronId id)
    {
        const string prefix = ConversationMigrationService.ConversationsKeyPrefix;
        var raw = id.Key.StartsWith(prefix, StringComparison.Ordinal) ? id.Key[prefix.Length..] : id.Key.Replace('/', '-');
        return ConversationId.TryParse(raw, out var parsed) ? parsed : ConversationId.Parse("main");
    }

    public static bool IsPostureLocked(ConversationState s) =>
        s.PostureLocked || s.Log.Length > 0 || s.ArchivedPages.Length > 0 || s.Agents.Length > 0 || s.Participants.Length > 0 || s.Members.Length > 0 || s.PinnedScreens.Length > 0;

    public static void ValidateKindMatchesPosture(ThreadTrustPosture posture, ThreadKind kind)
    {
        var valid = posture switch
        {
            ThreadTrustPosture.OwnerTrusted => kind is ThreadKind.DirectAssistant or ThreadKind.Squad,
            ThreadTrustPosture.CrossBrainShared => kind is ThreadKind.DirectPerson or ThreadKind.SharedRoom,
            _ => false,
        };
        if (!valid) { throw new ArgumentException($"ThreadKind '{kind}' is incompatible with ThreadTrustPosture '{posture}'.", nameof(kind)); }
    }

    public IDisposable? OwnModuleIfForeign()
    {
        if (context.Caller is { Brain: var b } && b == id.Brain) { return null; }
        var edge = services?.GetService<EdgeAuthority>();
        return edge?.Enter(edge.Module(IConversation.Type, id.Brain));
    }

    /// <summary>
    /// Enters the AI module of <paramref name="targetBrain"/> when it is not this conversation's
    /// brain. Personal memory lives in each participant's own brain, so a call summary written by
    /// the call host must cross into every participant's brain as that brain's own AI module,
    /// never as the host's person.
    /// </summary>
    public IDisposable? ModuleOf(BrainId targetBrain)
    {
        if (targetBrain == id.Brain) { return null; }
        var edge = services?.GetService<EdgeAuthority>();
        return edge?.Enter(edge.Module(AIModule.ModuleName, targetBrain));
    }

    public async Task<string> RequireSeat(ConversationState state, bool requireEditor)
    {
        var caller = context.Caller ?? throw new UnauthorizedAccessException($"{id}: the call carries no caller.");
        if (caller.Brain == id.Brain) { return caller.For?.Account ?? id.Brain.Value; }
        if (state.TrustPosture != ThreadTrustPosture.CrossBrainShared)
        { throw new UnauthorizedAccessException($"Thread '{id.Key}' admits only its owner."); }
        var account = caller.For?.Account;
        if (string.IsNullOrEmpty(account))
        { throw new UnauthorizedAccessException($"Thread '{id.Key}' admits its host and the friends its host invited."); }
        var member = state.Members.FirstOrDefault(m => string.Equals(m.Account, account, StringComparison.Ordinal) && m.Brain == caller.Brain);
        if (member is null || !await IsFriendAsync(account))
        { throw new UnauthorizedAccessException($"Thread '{id.Key}' admits its host and the friends its host invited."); }
        if (requireEditor && member.Role != Role.Editor)
        { throw new UnauthorizedAccessException($"Thread '{id.Key}' requires Editor role for this action."); }
        return account;
    }

    private async Task<bool> IsFriendAsync(string account)
    {
        if (services?.GetService<IFriendCheck>() is not { } roster) { return false; }
        var edge = services.GetService<EdgeAuthority>();
        using var module = edge?.Enter(edge.Module(IConversation.Type, id.Brain));
        return await roster.IsFriend(id.Brain, account);
    }

    public async Task SyncPersistedOffersAsync(ConversationState state, CancellationToken ct)
    {
        if (state.TrustPosture != ThreadTrustPosture.CrossBrainShared || state.Members.Length == 0) { return; }
        if (services?.GetService<IBrainOwners>() is not { } owners) { return; }
        var ownerAccount = await owners.OwnerAccount(id.Brain, ct);
        foreach (var m in state.Members)
        {
            if (string.IsNullOrWhiteSpace(m.Account) || string.Equals(m.Account, ownerAccount, StringComparison.Ordinal)) { continue; }
            try
            {
                if (await context.Offers.RoleOf(id, m.Account, ct) is null) { await context.Offers.Offer(id, m.Account, m.Role, ct); }
            }
            catch (UnauthorizedAccessException error) { Warn_conversation_member_offer_refused(logger, error); }
        }
    }

    public IThreadDirectory DirectoryOf(BrainId targetBrain)
        => targetBrain == id.Brain
            ? brain.Get<IThreadDirectory>(new NeuronId(targetBrain, Threads.Type, IThreadDirectory.DefaultKey))
            : context.Get<IThreadDirectory>(new BindingTarget.Offered(targetBrain, new NeuronId(targetBrain, Threads.Type, IThreadDirectory.DefaultKey)));

    public async Task<string?> ResolveHostDisplayNameAsync()
    {
        if (context.ClassOf("os.profile") is not null)
        {
            try
            {
                using var own = OwnModuleIfForeign();
                var profile = await brain.Get<IProfile>(new NeuronId(id.Brain, "os.profile", "profile")).Read();
                if (!string.IsNullOrWhiteSpace(profile.DisplayName) && !string.Equals(profile.DisplayName, "User", StringComparison.Ordinal))
                {
                    return profile.DisplayName.Trim();
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Warn_reading_host_profile_display_name_fo(logger, ex);
            }
        }

        if (services?.GetService<IBrainOwners>() is { } owners)
        {
            var hostAccount = await owners.OwnerAccount(id.Brain);
            if (!string.IsNullOrWhiteSpace(hostAccount))
            {
                return hostAccount.Trim();
            }
        }

        return null;
    }

    internal static Caller HostCaller(EdgeAuthority edge, string principal, string account, NeuronId thread)
        => edge.RelayedPerson(principal, account, thread.Brain, via: thread, inside: true);

    // Resolve the host caller as a value. The caller that enters the ambient scope must be the one that makes
    // the call: an AsyncLocal taken inside an async helper is restored when the helper returns, so returning
    // an IDisposable from an async method would leave the caller of this frame unchanged.
    private async ValueTask<Caller?> ResolveHostRelayCallerAsync()
    {
        if (services?.GetService<EdgeAuthority>() is not { } edge)
        {
            return null;
        }

        if (context.Caller is { Brain: var sameBrain } && sameBrain == id.Brain && context.Caller.For is { } samePerson
            && !string.IsNullOrWhiteSpace(samePerson.Principal) && !string.IsNullOrWhiteSpace(samePerson.Account))
        {
            return HostCaller(edge, samePerson.Principal, samePerson.Account, id);
        }

        if (services.GetService<IBrainOwners>() is { } owners && await owners.OwnerIdentity(id.Brain) is { } owner)
        {
            return HostCaller(edge, owner.Principal, owner.Account, id);
        }

        return HostCaller(edge, id.Brain.Value, id.Brain.Value, id);
    }

    private IDisposable? EnterHostRelayScope(Caller? caller)
        => caller is not null && services?.GetService<EdgeAuthority>() is { } edge ? edge.Enter(caller) : null;

    public async Task NudgeDirectoriesAsync(ConversationState state)
    {
        var preview = LatestPreview(state);
        if (context.ClassOf(Threads.Type) is not null)
        {
            try
            {
                using var own = OwnModuleIfForeign();
                await DirectoryOf(id.Brain).Changed(id, state.Revision, preview);
            }
            catch (UnauthorizedAccessException refused) { Warn_the_host_s_thread_directory_refused_(logger, refused); }
        }
        if (state.Members.Length == 0) { return; }
        using (EnterHostRelayScope(await ResolveHostRelayCallerAsync()))
        {
            foreach (var member in state.Members)
            {
                try { await DirectoryOf(member.Brain).Changed(id, state.Revision, preview); }
                catch (UnauthorizedAccessException refused) { Warn_a_participant_s_thread_directory_ref(logger, refused); }
            }
        }
    }

    public async Task NotifyCallActivityAsync(ConversationState state, BrainId callerBrain, string roomId, bool active, bool videoEnabled, string? hostBrain = null)
    {
        if (context.ClassOf(Threads.Type) is not null && callerBrain != id.Brain)
        {
            try
            {
                using var own = OwnModuleIfForeign();
                await DirectoryOf(id.Brain).CallActivity(id, roomId, active, videoEnabled, hostBrain: hostBrain, callerName: null);
            }
            catch (Exception refused) when (refused is not OperationCanceledException)
            {
                Warn_the_host_s_thread_directory_refused__1(logger, refused);
            }
        }

        if (state.Members.Length == 0) { return; }
        using (EnterHostRelayScope(await ResolveHostRelayCallerAsync()))
        {
            foreach (var member in state.Members)
            {
                if (member.Brain == callerBrain) { continue; }
                try
                {
                    await DirectoryOf(member.Brain).CallActivity(id, roomId, active, videoEnabled, hostBrain: hostBrain, callerName: null);
                }
                catch (Exception refused) when (refused is not OperationCanceledException)
                {
                    Warn_a_participant_s_thread_directory_ref_1(logger, refused);
                }
            }
        }
    }

    public async Task EnforceTrialTurnPolicyAsync()
    {
        if (services?.GetService<IBrainCapabilityPolicy>() is { } policy)
        {
            var decision = await policy.EvaluateAsync(Scope, BrainCapability.AssistantTurn, id.FullKey());
            if (!decision.Allowed) { throw new ClaimRequiredException(decision); }
        }
        if (services?.GetService<IBrainResidencyRegistry>() is { } reg && reg.TryGetEphemeral(Scope, out var ephemeral) && !reg.TryConsumeTurn(Scope, out _))
        {
            throw new ClaimRequiredException(CapabilityDecision.RequireClaim(
                BrainCapability.AssistantTurn,
                $"You've reached the {ephemeral.MaxTrialTurns}-turn trial limit. Sign in to claim this workspace and continue your conversation without losing anything.",
                id.FullKey(),
                CapabilityDecision.TrialTurnsExhaustedCode,
                remainingTurns: 0));
        }
    }

    public Type RequirePinnableScreen(string screenType)
    {
        var screenClass = context.ClassOf(screenType);
        SharedRoomAgentPolicy.ValidateShareableScreenClass(screenType, screenClass, $"thread '{id.Key}'");
        return screenClass!;
    }

    public ContractState ToContractState(
        ConversationState s,
        ConversationId convId,
        Dictionary<string, DateTimeOffset> presence,
        IReadOnlyDictionary<string, ReplyBuffer>? replies = null,
        LoggedEntry[]? hydratedLog = null)
    {
        var activeRun = s.ActiveRun is { } active
            && replies is not null
            && replies.TryGetValue(active.RunId, out var liveBuf)
            && liveBuf.Visible.Length > (active.Reply?.Length ?? 0)
            ? active with { Reply = liveBuf.Visible }
            : s.ActiveRun;

        var effectiveLog = hydratedLog ?? s.Log;
        return new(
            convId,
            s.Revision,
            [.. s.Participants],
            [.. effectiveLog.Select(static l => l.Entry)],
            activeRun,
            [.. s.Runs],
            s.Blocked,
            s.TrustPosture == ThreadTrustPosture.CrossBrainShared ? [] : [.. s.Agents.SelectMany(static a => a.Definition.Contexts).Distinct(StringComparer.Ordinal)])
        {
            Replacing = s.Replacing,
            TrustPosture = s.TrustPosture,
            Kind = s.Kind,
            Title = s.Title,
            LeadAgentId = s.LeadAgentId,
            PinnedScreens = s.PinnedScreens,
            PresentAccounts = ActivePresence(presence),
            SeatedAgents = ProjectAgents(s),
            HandoffLimitNotice = s.HandoffLimitNotice,
            Archived = s.Archived,
        };
    }

    public string[] ActivePresence(Dictionary<string, DateTimeOffset> presence)
    {
        var now = clock.GetUtcNow();
        return [.. presence.Where(kv => now - kv.Value <= PresenceTtl).Select(static kv => kv.Key).OrderBy(static a => a, StringComparer.Ordinal)];
    }

    public SeatedAgentSummary[] ProjectAgents(ConversationState state)
    {
        if (state.Agents.Length == 0) { return []; }
        var leadToken = (string.IsNullOrWhiteSpace(state.LeadAgentId) ? DefaultAgentId : state.LeadAgentId).Trim().TrimStart('@');
        return [.. state.Agents.Select(a =>
        {
            var token = !string.IsNullOrWhiteSpace(a.Definition.Handle) ? a.Definition.Handle.TrimStart('@')
                : a.AgentId.StartsWith("agent-", StringComparison.OrdinalIgnoreCase) && a.AgentId.Length > 6 ? a.AgentId[6..] : a.AgentId;
            var handle = "@" + token;
            var isLead = string.Equals(a.AgentId, leadToken, StringComparison.OrdinalIgnoreCase) || string.Equals(token, leadToken, StringComparison.OrdinalIgnoreCase);
            var model = a.Definition.Model?.Model is { Length: > 0 } m ? new ModelId(m) : (ModelId?)null;
            return new SeatedAgentSummary(a.AgentId, string.IsNullOrWhiteSpace(a.Definition.DisplayName) ? a.AgentId : a.Definition.DisplayName, handle, a.Definition.MemoryScopeKey, isLead, model);
        })];
    }

    public static ConversationEntry ResolveSenderForViewer(ConversationEntry entry, string viewerAccount)
    {
        if (entry is not Said said || said.Sender is { Kind: SenderKind.Agent } || said.By is Participant.Assistant) { return entry; }
        var accountId = said.Sender?.AccountId ?? (said.By is Participant.Human h ? h.Account.Value : "unknown");
        var displayName = said.Sender?.DisplayName ?? accountId;
        var kind = string.Equals(accountId, viewerAccount, StringComparison.OrdinalIgnoreCase) ? SenderKind.Self : SenderKind.Human;
        return said with { Sender = new SenderIdentity(accountId, displayName, kind) };
    }

    public static Participant[] WithParticipants(Participant[] existing, params Participant[] additions)
    {
        List<Participant>? list = null;
        foreach (var addition in additions)
        {
            if (!(list is null ? existing.Contains(addition) : list.Contains(addition)))
            {
                list ??= [.. existing];
                list.Add(addition);
            }
        }
        return list is null ? existing : [.. list];
    }

    public static string LatestPreview(ConversationState state)
    {
        for (var i = state.Log.Length - 1; i >= 0; i--)
        {
            if (state.Log[i].Entry is Said { Visible: Visibility.Everyone, Deleted: false } said && !string.IsNullOrWhiteSpace(said.Text))
            {
                return Threads.PreviewFrom(said.Text) ?? "";
            }
        }
        return "";
    }

    public static string SummarizePrompt(string maskedText, AttachmentRef[]? attachments)
    {
        if (!string.IsNullOrWhiteSpace(maskedText)) { return maskedText; }
        if (attachments is not { Length: > 0 }) { return string.Empty; }
        var transcript = attachments.FirstOrDefault(static a => !string.IsNullOrWhiteSpace(a.Transcript))?.Transcript;
        if (!string.IsNullOrWhiteSpace(transcript)) { return transcript; }
        return attachments.Length == 1 ? $"[{attachments[0].Kind}: {attachments[0].FileName}]" : $"[{attachments.Length} attachments]";
    }

    public static string ClipActivity(string text)
        => text.Length <= MaxActivityPreviewCharacters ? text : text[..MaxActivityPreviewCharacters];

    public static ConversationEntry[] BuildCardEntries(UiCardPayload[]? cards, string replyId, Participant assistant, DateTimeOffset now)
    {
        if (cards is not { Length: > 0 }) { return []; }
        var list = new ConversationEntry[cards.Length];
        for (var i = 0; i < cards.Length; i++)
        {
            var c = cards[i];
            list[i] = new Returned(EntryIds.Result(replyId, $"card-{i}"), assistant, now, c.Kind, c.NodeJson ?? "{}", Ok: true,
                new CardEntry(c.Kind, c.Title, c.NodeJson), Visibility.Everyone);
        }
        return list;
    }

    public static AgentRun[] KeepRun(AgentRun[] runs, AgentRun run, int maxKept = 64)
        => [.. runs.Where(item => item.RunId != run.RunId).TakeLast(maxKept - 1), run];

    public async Task<(ConversationState? NextState, ConversationEntry Entry, UserMessagePosted? Signal, string? Activity)> PrepareUserMessageAsync(
        ConversationState state,
        ConversationId convId,
        string author,
        bool isSameBrain,
        BrainId callerBrain,
        string text,
        AttachmentRef[]? attachments,
        string? clientMessageId,
        EntryId? replyTo,
        int maxSayChars,
        ModelId? model = null)
    {
        var isShared = state.TrustPosture == ThreadTrustPosture.CrossBrainShared;
        var hasAttachments = attachments is { Length: > 0 };
        var normalized = isShared ? (text?.Trim() ?? string.Empty) : (text ?? string.Empty);
        if (hasAttachments) { AttachmentValidator.ValidateTurnAttachments(attachments); }
        if (!hasAttachments && string.IsNullOrWhiteSpace(normalized))
        {
            throw new ArgumentException($"Message text must contain 1 to {maxSayChars} characters.", nameof(text));
        }
        if (normalized.Length > maxSayChars)
        {
            throw new ArgumentOutOfRangeException(nameof(text), $"Message text must contain 1 to {maxSayChars} characters.");
        }
        var speaker = new Participant.Human(new AccountId(author));
        var cleanMsgId = string.IsNullOrWhiteSpace(clientMessageId) ? null : clientMessageId.Trim();
        if (cleanMsgId is not null && ConversationLog.SaidWithMessageId(state.Log, cleanMsgId, speaker) is { } existing)
        {
            return (null, existing, null, null);
        }
        if (!isShared) { await EnforceTrialTurnPolicyAsync(); }
        var sanitized = !hasAttachments ? null : isShared
            ? (isSameBrain ? await Attachments(convId).SealForMembers(attachments!, state.Members) : await Attachments(convId).ReceiveForeign(attachments!, callerBrain))
            : await Attachments(convId).Sanitize(attachments!);
        var masked = string.IsNullOrEmpty(normalized) ? string.Empty : await Mask(normalized);
        var entry = new Said(EntryIds.Said(Guid.NewGuid().ToString("N")), speaker, clock.GetUtcNow(), masked,
            Sender: new SenderIdentity(author, author, isShared && !isSameBrain ? SenderKind.Human : SenderKind.Self),
            Attachments: sanitized, MessageId: cleanMsgId, ReplyTo: replyTo);
        var next = state with { PostureLocked = true, Participants = WithParticipants(state.Participants, speaker), Log = ConversationLog.Append(state.Log, state.Revision + 1, entry), HandoffLimitNotice = null };
        var targetHandle = SharedRoomAgentPolicy.ExtractMentions(masked).FirstOrDefault();
        var modelId = model is { Value.Length: > 0 } m ? m.Value.Trim() : null;
        var signal = new UserMessagePosted(convId, entry.Id, masked, author, state.TrustPosture, state.Revision + 1, sanitized, cleanMsgId, targetHandle, modelId);
        return (next, entry, signal, SummarizePrompt(masked, sanitized));
    }

    public (ConversationState NextState, ConversationEntry Entry, AssistantReplyPosted? Signal) PrepareAssistantReply(
        ConversationState state,
        ConversationId convId,
        string replyId,
        EntryId entryId,
        string agentHandle,
        string maskedText,
        ModelId? model,
        Visibility visibility,
        UiCardPayload[]? cards,
        EntryId? replaces)
    {
        var now = clock.GetUtcNow();
        var seated = state.Agents.FirstOrDefault(a => string.Equals(a.AgentId, agentHandle, StringComparison.OrdinalIgnoreCase));
        var displayName = seated?.Definition.DisplayName
            ?? (state.TrustPosture == ThreadTrustPosture.CrossBrainShared ? SharedRoomAgentPolicy.DefaultRoomDisplayName : agentHandle);
        var assistant = new Participant.Assistant(agentHandle);
        var entry = new Said(entryId, assistant, now, maskedText, model, replaces, new SenderIdentity(agentHandle, displayName, SenderKind.Agent, state.TrustPosture == ThreadTrustPosture.CrossBrainShared), Visible: visibility);
        var cardEntries = BuildCardEntries(cards, replyId, assistant, now);
        var run = (state.ActiveRun is { RunId: var activeId } && activeId == replyId ? state.ActiveRun : new AgentRun(replyId, AgentRunStatus.Completed, "", now)) with
        { Status = AgentRunStatus.Completed, EndedAt = now, Reply = maskedText, Posted = entryId.Value.StartsWith("post/", StringComparison.Ordinal) };
        var next = state with { PostureLocked = true, Participants = WithParticipants(state.Participants, assistant), Log = ConversationLog.Append(state.Log, state.Revision + 1, [.. cardEntries, entry]), ActiveRun = null, Replacing = null, Runs = KeepRun(state.Runs, run) };
        var signal = visibility == Visibility.Everyone ? new AssistantReplyPosted(convId, entryId, replyId, agentHandle, maskedText, state.Revision + 1, cards) : null;
        return (next, entry, signal);
    }

    public async Task<(ConversationState NextState, UserMessagePosted UserSignal, AssistantReplyPosted ReplySignal, string Activity)?> PrepareVoicedAsync(
        ConversationState state,
        ConversationId convId,
        AccountId account,
        string heard,
        string reply,
        ModelId model,
        string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(heard);
        ArgumentException.ThrowIfNullOrWhiteSpace(reply);
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        if (string.IsNullOrWhiteSpace(model.Value)) { throw new ArgumentException("Voice exchange requires a model id.", nameof(model)); }
        var heardId = EntryIds.Heard(id);
        var spokenId = EntryIds.Spoken(id);
        if (state.Log.Any(item => item.Entry.Id == heardId || item.Entry.Id == spokenId)) { return null; }
        var maskedHeard = await Mask(heard);
        var maskedReply = await Mask(reply);
        var now = clock.GetUtcNow();
        var speaker = new Participant.Human(account);
        var agentId = state.Agents.FirstOrDefault()?.AgentId ?? DefaultAgentId;
        var assistant = new Participant.Assistant(agentId);
        var hEntry = new Said(heardId, speaker, now, maskedHeard, Sender: new SenderIdentity(account.Value, account.Value, SenderKind.Self));
        var sEntry = new Said(spokenId, assistant, now, maskedReply, model, Sender: new SenderIdentity(agentId, state.Agents.FirstOrDefault()?.Definition.DisplayName ?? agentId, SenderKind.Agent));
        var next = state with { PostureLocked = true, Participants = WithParticipants(state.Participants, speaker, assistant), Log = ConversationLog.Append(state.Log, state.Revision + 1, hEntry, sEntry) };
        var uSig = new UserMessagePosted(convId, heardId, maskedHeard, account.Value, state.TrustPosture, state.Revision + 1);
        var rSig = new AssistantReplyPosted(convId, spokenId, "voice/" + id, agentId, maskedReply, state.Revision + 1);
        return (next, uSig, rSig, maskedHeard);
    }

    public static ConversationState? PrepareSeat(ConversationState state, string agentId, AgentDefinition definition, bool humanPresent)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(agentId);
        AgentDefinitionRules.Validate(definition);
        var trimmed = agentId.Trim();
        var norm = AgentDefinitionRules.Normalize(definition);
        if (norm.Responder is not null && !humanPresent) { throw new UnauthorizedAccessException("Only a person in person may seat an external responder."); }
        if (state.TrustPosture == ThreadTrustPosture.CrossBrainShared) { norm = SharedRoomAgentPolicy.Confine(norm, state.Title); SharedRoomAgentPolicy.AssertConfined(norm); }
        var idx = Array.FindIndex(state.Agents, a => string.Equals(a.AgentId, trimmed, StringComparison.Ordinal));
        if (idx >= 0 && AgentDefinitionRules.AreEqual(state.Agents[idx].Definition, norm)) { return null; }
        var agents = state.Agents.ToList();
        var seated = new SeatedAgent(trimmed, norm);
        if (idx >= 0) { agents[idx] = seated; } else { agents.Add(seated); }
        return state with { PostureLocked = true, Participants = WithParticipants(state.Participants, new Participant.Assistant(trimmed)), Agents = [.. agents] };
    }

    public async Task<(ConversationState NextState, BrainId TargetBrain)> InviteAsync(ConversationState state, AccountId friend, BrainId? friendBrain, Role role)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(friend.Value);
        if (state.TrustPosture != ThreadTrustPosture.CrossBrainShared) { throw new UnauthorizedAccessException("OwnerTrusted conversations cannot invite external friends; create a CrossBrainShared thread instead."); }
        if (friendBrain is not { } targetBrain || string.IsNullOrWhiteSpace(targetBrain.Value)) { throw new ArgumentException("Inviting a friend to a CrossBrainShared thread requires their BrainId.", nameof(friendBrain)); }
        var account = friend.Value.Trim();
        await context.Wires.Ensure<FriendRemoved>(FriendsDefaults.Id(id.Brain.Value));
        await context.Offers.Offer(id, account, role);
        foreach (var p in state.PinnedScreens) { await context.Offers.Offer(new NeuronId(id.Brain, p.ScreenType, p.ScreenKey), account, role); }
        var members = state.Members.Where(m => !string.Equals(m.Account, account, StringComparison.Ordinal)).Append(new SeatedMember(account, targetBrain, role)).ToArray();
        return (state with { PostureLocked = true, Members = members, Participants = WithParticipants(state.Participants, new Participant.Human(new AccountId(account))) }, targetBrain);
    }

    public async Task<ConversationState?> PinAsync(ConversationState state, string screenType, string screenKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(screenType);
        ArgumentException.ThrowIfNullOrWhiteSpace(screenKey);
        var type = screenType.Trim(); var key = screenKey.Trim();
        RequirePinnableScreen(type);
        if (state.PinnedScreens.Any(p => p.ScreenType == type && p.ScreenKey == key)) { return null; }
        var next = state with { PostureLocked = true, PinnedScreens = [.. state.PinnedScreens, new PinnedScreen(type, key)] };
        var screenId = new NeuronId(id.Brain, type, key);
        foreach (var m in state.Members) { await context.Offers.Offer(screenId, m.Account, m.Role); }
        return next;
    }

    public async Task<PublishedView> ActAsync(ConversationState state, string screenType, string screenKey, Command command)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(screenType);
        ArgumentException.ThrowIfNullOrWhiteSpace(screenKey);
        ArgumentNullException.ThrowIfNull(command);
        await RequireSeat(state, requireEditor: true);
        var type = screenType.Trim(); var key = screenKey.Trim();
        if (!state.PinnedScreens.Any(p => p.ScreenType == type && p.ScreenKey == key))
        { throw new ActivationRefusedException(ActivationRefusedException.UnknownChild, $"Screen '{type}/{key}' is not pinned in thread '{id.Key}'."); }
        RequirePinnableScreen(type);
        var screen = brain.Get<IScreen>(new NeuronId(id.Brain, type, key));
        await screen.Dispatch(command);
        return await screen.Read() ?? throw new InvalidOperationException($"Pinned screen '{type}/{key}' produced no published view.");
    }

    public async Task<ConversationState?> RevokeMemberAsync(ConversationState state, string account)
    {
        using var _ = OwnModuleIfForeign();
        await context.Offers.Revoke(id, account);
        foreach (var p in state.PinnedScreens) { await context.Offers.Revoke(new NeuronId(id.Brain, p.ScreenType, p.ScreenKey), account); }
        if (state.Members.All(m => !string.Equals(m.Account, account, StringComparison.Ordinal))) { return null; }
        return state with
        {
            Members = [.. state.Members.Where(m => !string.Equals(m.Account, account, StringComparison.Ordinal))],
            Participants = [.. state.Participants.Where(p => p is not Participant.Human h || !string.Equals(h.Account.Value, account, StringComparison.Ordinal))],
        };
    }

    public async Task<(ConversationState NextState, bool Announce)?> TryImportLegacyAsync(ConversationState state, AccountId callerAccount)
    {
        if (state.Imported || state.TrustPosture == ThreadTrustPosture.CrossBrainShared || MigrationService is not { } svc) { return null; }
        var migrated = await svc.MigrateLegacyAgentAsync(id, callerAccount);
        if (migrated.Status == ConversationMigrationStatus.Failed) { return null; }
        var next = migrated.Status == ConversationMigrationStatus.NothingToMigrate
            ? state with { Imported = true }
            : ConversationMigrationService.ApplyToState(state, migrated, callerAccount, DefaultAgentId, 64) with { PostureLocked = true };
        return (next, migrated.Status == ConversationMigrationStatus.Migrated);
    }

    internal static NeuronId NormalizeContextNeuronId(BrainId brainId, string key)
    {
        var trimmed = key.Trim().TrimStart('/');
        var prefix = brainId.Value + "/";
        if (trimmed.StartsWith(prefix, StringComparison.Ordinal))
        {
            trimmed = trimmed[prefix.Length..];
        }
        return new NeuronId(brainId, "agent-context", trimmed);
    }

    public async Task<string?> ActiveInterruptReasonAsync(ConversationState state)
    {
        if (state.TrustPosture == ThreadTrustPosture.CrossBrainShared || context.ClassOf("agent-context") is null) { return null; }
        foreach (var key in state.Agents.SelectMany(static a => a.Definition.Contexts).Distinct(StringComparer.Ordinal))
        {
            var snap = await brain.Get<Agents.Context.IAgentContext>(NormalizeContextNeuronId(id.Brain, key)).Read();
            var hit = snap.Entries.FirstOrDefault(static e => e.EffectiveTags.Contains(Agents.Context.ContextTags.Interrupt, StringComparer.Ordinal) && e.Provenance?.Trust is Agents.Context.ContextTrust.User or Agents.Context.ContextTrust.Platform);
            if (hit is not null) { return hit.Text; }
        }
        return null;
    }

    public async Task<ConversationView> BuildViewAsync(
        ConversationState state,
        ConversationId convId,
        Dictionary<string, DateTimeOffset> presence,
        IReadOnlyDictionary<string, ReplyBuffer> replies,
        long? sinceRevision,
        bool isOwner,
        string ownerAccount)
    {
        var viewerAccount = isOwner ? ownerAccount : await RequireSeat(state, requireEditor: false);
        var blocked = state.Blocked || (isOwner && await ActiveInterruptReasonAsync(state) is not null);
        var combinedLog = await ConversationCasPageStore.LoadCombinedLogAsync(state, id.Brain, CasStore, sinceRevision);
        var contract = ToContractState(state, convId, presence, replies, combinedLog) with { Blocked = blocked };
        var entries = ConversationLog.Visible(combinedLog, sinceRevision, owner: isOwner);
        entries = [.. entries.Select(e => ResolveSenderForViewer(e, viewerAccount))];
        var view = contract.ToView(entries);
        return isOwner ? view : view with { Active = null, Runs = [], Blocked = false, Contexts = [] };
    }

    public sealed partial class ReplyBuffer(string agentHandle, EntryId entryId)
    {
        public string AgentHandle { get; } = agentHandle;
        public EntryId EntryId { get; } = entryId;
        public System.Text.StringBuilder Raw { get; } = new();
        public string Visible { get; private set; } = string.Empty;
        public int ConfirmedRawIndex { get; private set; }
        public int StreamedLength { get; set; }
        public int? Holdback { get; set; }

        public async Task<string> AppendAndMaskSafeDeltaAsync(string textDelta, int holdback, Func<string?, Task<string>> maskAsync)
        {
            Raw.Append(textDelta);
            var windowLen = Raw.Length - ConfirmedRawIndex;
            if (windowLen <= 0)
            {
                return string.Empty;
            }

            if (holdback <= 0)
            {
                var masked = await maskAsync(Raw.ToString(ConfirmedRawIndex, windowLen));
                ConfirmedRawIndex = Raw.Length;
                if (masked.Length == 0)
                {
                    return string.Empty;
                }
                Visible += masked;
                StreamedLength = Visible.Length;
                return masked;
            }

            if (windowLen <= holdback)
            {
                return string.Empty;
            }

            var window = Raw.ToString(ConfirmedRawIndex, windowLen);
            var rawSuffix = window[(windowLen - holdback)..];
            var maskedWindow = await maskAsync(window);
            if (maskedWindow.Length < holdback || !maskedWindow.AsSpan().EndsWith(rawSuffix.AsSpan(), StringComparison.Ordinal))
            {
                return string.Empty;
            }

            var safeDelta = maskedWindow[..(maskedWindow.Length - holdback)];
            ConfirmedRawIndex += windowLen - holdback;
            if (safeDelta.Length == 0)
            {
                return string.Empty;
            }

            Visible += safeDelta;
            StreamedLength = Visible.Length;
            return safeDelta;
        }

        public async Task<(string FullMasked, string RemainingDelta)> FlushAsync(Func<string?, Task<string>> maskAsync)
        {
            var remainingLen = Raw.Length - ConfirmedRawIndex;
            var tailMasked = remainingLen > 0 ? await maskAsync(Raw.ToString(ConfirmedRawIndex, remainingLen)) : string.Empty;
            ConfirmedRawIndex = Raw.Length;
            if (tailMasked.Length > 0)
            {
                Visible += tailMasked;
            }

            var delta = Visible.Length > StreamedLength ? Visible[StreamedLength..] : string.Empty;
            StreamedLength = Visible.Length;
            return (Visible, delta);
        }
    }

    private sealed partial class NoOpRedactor : ISecretRedactor
    {
        public static NoOpRedactor Instance { get; } = new();
        public ValueTask<string?> Redact(string? text, CancellationToken cancellationToken) => ValueTask.FromResult(text);
        public ValueTask<int> TailLength(CancellationToken cancellationToken) => ValueTask.FromResult(0);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "conversation member offer refused")]
    private static partial void Warn_conversation_member_offer_refused(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "reading host profile display name for DM invite")]
    private static partial void Warn_reading_host_profile_display_name_fo(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "the host's thread directory refused the notice of a change")]
    private static partial void Warn_the_host_s_thread_directory_refused_(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "a participant's thread directory refused the notice of a change")]
    private static partial void Warn_a_participant_s_thread_directory_ref(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "the host's thread directory refused the call activity notice")]
    private static partial void Warn_the_host_s_thread_directory_refused__1(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "a participant's thread directory refused the call activity notice")]
    private static partial void Warn_a_participant_s_thread_directory_ref_1(ILogger logger, Exception exception);
}
