using IntoChat.Access;
using IntoChat.Brains;
using IntoChat.Capabilities.Identity;
using IntoChat.Capabilities.Secrets;
using IntoChat.Chat;
using IntoChat.Modules.AI.Agents;
using IntoChat.Modules.AI.Agents.Context;
using IntoChat.Modules.AI.Memory;
using IntoChat.Modules.AI.Models;
using IntoChat.Neurons;
using IntoChat.State;
using IntoChat.UI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.Modules.AI.Conversations;

internal sealed class ConversationSupport(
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
    private ConversationMessagePrep? _prep;

    public ISecretRedactor? Redactor { get; } = redactor ?? (services is not null ? new SecretRedactor(services) : null);
    public ConversationRoomSupport Room { get; } = new(services, context, brain, id, () => OwnModuleIfForeignCore(services, context, id), logger);
    public string DefaultAgentId => ChatDefaults.DefaultAgentId;
    public bool IsVirtualClock => !ReferenceEquals(context.Time, TimeProvider.System);
    public string Scope => BrainKey.ScopeOf(id.FullKey()) ?? id.Brain.Value;
    public INeuronProxies? Proxies => services?.GetService<INeuronProxies>();
    public IBrainCasStore? CasStore => services?.GetService<IBrainCasStore>();
    private ConversationMessagePrep Prep => _prep ??= new(clock, DefaultAgentId, Mask, EnforceTrialTurnPolicyAsync, Attachments);

    public IPersonalMemory? PersonalMemory(BrainId targetBrain)
        => targetBrain == id.Brain
            ? brain.Get<IPersonalMemory>(IPersonalMemory.DefaultKey)
            : Proxies?.Get<IPersonalMemory>(new NeuronId(targetBrain, "ai.personal-memory", IPersonalMemory.DefaultKey));

    public SharedThreadAttachments Attachments(ConversationId convId)
        => _attachments ??= new(services!, context, id, convId, Mask, OwnModuleIfForeign, logger);

    public async Task<string> Mask(string? text)
        => string.IsNullOrEmpty(text) ? string.Empty : (Redactor is not null ? await Redactor.Redact(text, CancellationToken.None) : text) ?? string.Empty;

    public ValueTask<int> TailLength() => Redactor?.TailLength(CancellationToken.None) ?? ValueTask.FromResult(0);

    public static ConversationId ParseConvId(NeuronId id)
    {
        const string prefix = ChatDefaults.ThreadKeyPrefix;
        var raw = id.Key.StartsWith(prefix, StringComparison.Ordinal) ? id.Key[prefix.Length..] : id.Key.Replace('/', '-');
        return ConversationId.TryParse(raw, out var parsed) ? parsed : ConversationId.Parse(ChatDefaults.MainThreadId);
    }

    public static bool IsPostureLocked(ConversationState s)
        => s.PostureLocked || s.Log.Length > 0 || s.ArchivedPages.Length > 0 || s.Agents.Length > 0 || s.Participants.Length > 0 || s.Members.Length > 0 || s.PinnedScreens.Length > 0;

    public static void ValidateKindMatchesPosture(ThreadTrustPosture posture, ThreadKind kind)
    {
        var valid = (posture == ThreadTrustPosture.OwnerTrusted && kind is ThreadKind.DirectAssistant or ThreadKind.Squad)
            || (posture == ThreadTrustPosture.CrossBrainShared && kind is ThreadKind.DirectPerson or ThreadKind.SharedRoom);
        if (!valid) { throw new ArgumentException($"ThreadKind '{kind}' is incompatible with ThreadTrustPosture '{posture}'.", nameof(kind)); }
    }

    public IDisposable? OwnModuleIfForeign() => OwnModuleIfForeignCore(services, context, id);
    public IDisposable? ModuleOf(BrainId targetBrain) => targetBrain == id.Brain ? null : services?.GetService<CallerAuthority>() is { } edge ? edge.Enter(edge.Module(AIModule.ModuleName, targetBrain)) : null;

    public async Task EnforceTrialTurnPolicyAsync()
    {
        if (services?.GetService<IBrainCapabilityPolicy>() is { } policy)
        {
            var decision = await policy.EvaluateAsync(Scope, BrainCapability.AssistantTurn, id.FullKey());
            if (!decision.Allowed) { throw new ClaimRequiredException(decision); }
        }

        if (services?.GetService<IBrainResidencyRegistry>() is { } reg && reg.TryGetEphemeral(Scope, out var ephemeral) && !reg.TryConsumeTurn(Scope, out _))
        {
            throw new ClaimRequiredException(CapabilityDecision.RequireClaim(BrainCapability.AssistantTurn,
                $"You've reached the {ephemeral.MaxTrialTurns}-turn trial limit. Sign in to claim this workspace and continue your conversation without losing anything.",
                id.FullKey(), CapabilityDecision.TrialTurnsExhaustedCode, remainingTurns: 0));
        }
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
            var isLead = string.Equals(a.AgentId, leadToken, StringComparison.OrdinalIgnoreCase) || string.Equals(token, leadToken, StringComparison.OrdinalIgnoreCase);
            return new SeatedAgentSummary(a.AgentId, string.IsNullOrWhiteSpace(a.Definition.DisplayName) ? a.AgentId : a.Definition.DisplayName, "@" + token, a.Definition.MemoryScopeKey, isLead, a.Definition.Model?.Model is { Length: > 0 } m ? new ModelId(m) : null);
        })];
    }

    public static ConversationEntry ResolveSenderForViewer(ConversationEntry entry, string viewerAccount)
    {
        if (entry is not Said said || said.Sender is { Kind: SenderKind.Agent } || said.By is Participant.Assistant) { return entry; }
        var accountId = said.Sender?.AccountId ?? (said.By is Participant.Human h ? h.Account.Value : "unknown");
        var kind = string.Equals(accountId, viewerAccount, StringComparison.OrdinalIgnoreCase) ? SenderKind.Self : SenderKind.Human;
        return said with { Sender = new SenderIdentity(accountId, said.Sender?.DisplayName ?? accountId, kind) };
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
                return Threads.PreviewFrom(said.Text) ?? string.Empty;
            }
        }
        return string.Empty;
    }

    public static string SummarizePrompt(string maskedText, AttachmentRef[]? attachments)
    {
        if (!string.IsNullOrWhiteSpace(maskedText)) { return maskedText; }
        if (attachments is not { Length: > 0 }) { return string.Empty; }
        var transcript = attachments.FirstOrDefault(static a => !string.IsNullOrWhiteSpace(a.Transcript))?.Transcript;
        return !string.IsNullOrWhiteSpace(transcript) ? transcript : attachments.Length == 1 ? $"[{attachments[0].Kind}: {attachments[0].FileName}]" : $"[{attachments.Length} attachments]";
    }

    public static string ClipActivity(string text) => text.Length <= MaxActivityPreviewCharacters ? text : text[..MaxActivityPreviewCharacters];

    public static ConversationEntry[] BuildCardEntries(UiCardPayload[]? cards, string replyId, Participant assistant, DateTimeOffset now)
    {
        if (cards is not { Length: > 0 }) { return []; }
        var list = new ConversationEntry[cards.Length];
        for (var i = 0; i < cards.Length; i++)
        {
            var c = cards[i];
            list[i] = new Returned(EntryIds.Result(replyId, $"card-{i}"), assistant, now, c.Kind, c.NodeJson ?? "{}", Ok: true, new CardEntry(c.Kind, c.Title, c.NodeJson), Visibility.Everyone);
        }
        return list;
    }

    public static AgentRun[] KeepRun(AgentRun[] runs, AgentRun run, int maxKept = 64) => [.. runs.Where(item => item.RunId != run.RunId).TakeLast(maxKept - 1), run];

    public Task<(ConversationState? NextState, ConversationEntry Entry, UserMessagePosted? Signal, string? Activity)> PrepareUserMessageAsync(
        ConversationState state, ConversationId convId, string author, bool isSameBrain, BrainId callerBrain,
        string text, AttachmentRef[]? attachments, string? clientMessageId, EntryId? replyTo, int maxSayChars, ModelId? model = null)
        => Prep.PrepareUserMessageAsync(state, convId, author, isSameBrain, callerBrain, text, attachments, clientMessageId, replyTo, maxSayChars, model);

    public (ConversationState NextState, ConversationEntry Entry, AssistantReplyPosted? Signal) PrepareAssistantReply(
        ConversationState state, ConversationId convId, string replyId, EntryId entryId, string agentHandle,
        string maskedText, ModelId? model, Visibility visibility, UiCardPayload[]? cards, EntryId? replaces)
        => Prep.PrepareAssistantReply(state, convId, replyId, entryId, agentHandle, maskedText, model, visibility, cards, replaces);

    public Task<(ConversationState NextState, UserMessagePosted UserSignal, AssistantReplyPosted ReplySignal, string Activity)?> PrepareVoicedAsync(
        ConversationState state, ConversationId convId, AccountId account, string heard, string reply, ModelId model, string id)
        => Prep.PrepareVoicedAsync(state, convId, account, heard, reply, model, id);

    public static ConversationState? PrepareSeat(ConversationState state, string agentId, AgentDefinition definition, bool humanPresent)
        => ConversationMessagePrep.PrepareSeat(state, agentId, definition, humanPresent);

    internal static NeuronId NormalizeContextNeuronId(BrainId brainId, string key)
    {
        var trimmed = key.Trim().TrimStart('/');
        var prefix = brainId.Value + "/";
        return new NeuronId(brainId, "agent-context", trimmed.StartsWith(prefix, StringComparison.Ordinal) ? trimmed[prefix.Length..] : trimmed);
    }

    public async Task<string?> ActiveInterruptReasonAsync(ConversationState state)
    {
        if (state.TrustPosture == ThreadTrustPosture.CrossBrainShared || context.ClassOf("agent-context") is null) { return null; }
        foreach (var key in state.Agents.SelectMany(static a => a.Definition.Contexts).Distinct(StringComparer.Ordinal))
        {
            var snap = await brain.Get<IAgentContext>(NormalizeContextNeuronId(id.Brain, key)).Read();
            if (snap.Entries.FirstOrDefault(AgentTurnHelpers.IsTrustedInterrupt) is { } hit) { return hit.Text; }
        }
        return null;
    }

    public Task<ConversationView> BuildViewAsync(
        ConversationState state, ConversationId convId, Dictionary<string, DateTimeOffset> presence,
        IReadOnlyDictionary<string, ConversationReplyBuffer> replies, long? sinceRevision, bool isOwner, string ownerAccount)
        => BuildViewCoreAsync(state, convId, presence, replies, sinceRevision, isOwner, ownerAccount);

    private async Task<ConversationView> BuildViewCoreAsync(
        ConversationState state, ConversationId convId, Dictionary<string, DateTimeOffset> presence,
        IReadOnlyDictionary<string, ConversationReplyBuffer> replies, long? sinceRevision, bool isOwner, string ownerAccount)
    {
        var viewerAccount = isOwner ? ownerAccount : await Room.RequireSeat(state, requireEditor: false);
        var hold = isOwner ? await ActiveInterruptReasonAsync(state) : null;
        var combinedLog = services?.GetService<IConversationStore>() is { } convStore
            && await convStore.ReadAsync(id.Brain, convId, sinceRevision) is { Length: > 0 } stored
                ? stored
                : state.Log;
        var activeRun = state.ActiveRun is { } active && replies.TryGetValue(active.RunId, out var liveBuf) && liveBuf.Visible.Length > (active.Reply?.Length ?? 0)
            ? active with { Reply = liveBuf.Visible }
            : state.ActiveRun;
        var entries = ConversationLog.Visible(combinedLog, sinceRevision, owner: isOwner).Select(e => ResolveSenderForViewer(e, viewerAccount)).ToArray();
        var contexts = isOwner && state.TrustPosture != ThreadTrustPosture.CrossBrainShared
            ? state.Agents.SelectMany(static a => a.Definition.Contexts).Distinct(StringComparer.Ordinal).ToArray()
            : [];
        return new ConversationView(convId, state.Revision, [.. state.Participants], entries, isOwner ? activeRun : null, isOwner ? [.. state.Runs] : [], isOwner && (state.Blocked || hold is not null), contexts)
        {
            Replacing = state.Replacing, BlockedReason = isOwner ? hold : null, TrustPosture = state.TrustPosture, Kind = state.Kind,
            Title = state.Title, LeadAgentId = state.LeadAgentId, PinnedScreens = state.PinnedScreens, PresentAccounts = ActivePresence(presence),
            SeatedAgents = ProjectAgents(state), HandoffLimitNotice = state.HandoffLimitNotice, Archived = state.Archived,
        };
    }

    internal static Caller HostCaller(CallerAuthority edge, string principal, string account, NeuronId thread)
        => edge.RelayedPerson(principal, account, thread.Brain, via: thread, inside: true);

    private static IDisposable? OwnModuleIfForeignCore(IServiceProvider? services, INeuronContext context, NeuronId id)
    {
        if (context.Caller is { Brain: var b } && b == id.Brain) { return null; }
        var edge = services?.GetService<CallerAuthority>();
        return edge?.Enter(edge.Module(ChatDefaults.ThreadNeuronType, id.Brain));
    }
}
