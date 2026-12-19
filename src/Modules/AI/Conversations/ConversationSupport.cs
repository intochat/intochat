using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Components;
using DigitalBrain.Neurons;
using DigitalBrain.State;
using DigitalBrain.UI;
using DigitalBrain.Units;
using IntoChat.OS.Host.Conversations;
using IntoChat.OS.Host.Primitives;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Agents.Context;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Identity.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ContractState = IntoChat.OS.Modules.Flutter.Conversations.ConversationState;

namespace IntoChat.OS.Modules.AI.Conversations;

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
    public ConversationDefaults Defaults => services?.GetService<ConversationDefaults>() ?? ConversationDefaults.Generic;
    public string DefaultAgentId => Defaults.DefaultAgentId;
    public bool IsVirtualClock => !ReferenceEquals(context.Time, TimeProvider.System);
    public string Scope => BrainKey.ScopeOf(id.FullKey()) ?? id.Brain.Value;
    public IConversationMigrationService? MigrationService => services?.GetService<IConversationMigrationService>();
    public INeuronProxies? Proxies => services?.GetService<INeuronProxies>();
    public IBrainCasStore? CasStore => services?.GetService<IBrainCasStore>();
    private ConversationMessagePrep Prep => _prep ??= new(clock, DefaultAgentId, Mask, EnforceTrialTurnPolicyAsync, Attachments);

    public IPersonalMemory? PersonalMemory(BrainId targetBrain)
        => targetBrain == id.Brain ? brain.Get<IPersonalMemory>(IPersonalMemory.DefaultKey) : Proxies?.Get<IPersonalMemory>(new NeuronId(targetBrain, "ai.personal-memory", IPersonalMemory.DefaultKey));

    public SharedThreadAttachments Attachments(ConversationId convId)
        => _attachments ??= new(services!, context, id, convId, Mask, OwnModuleIfForeign, logger);

    public async Task<string> Mask(string? text)
        => string.IsNullOrEmpty(text) ? string.Empty : (Redactor is not null ? await Redactor.Redact(text, CancellationToken.None) : text) ?? string.Empty;

    public ValueTask<int> TailLength() => Redactor?.TailLength(CancellationToken.None) ?? ValueTask.FromResult(0);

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
        var valid = posture switch { ThreadTrustPosture.OwnerTrusted => kind is ThreadKind.DirectAssistant or ThreadKind.Squad, ThreadTrustPosture.CrossBrainShared => kind is ThreadKind.DirectPerson or ThreadKind.SharedRoom, _ => false };
        if (!valid) { throw new ArgumentException($"ThreadKind '{kind}' is incompatible with ThreadTrustPosture '{posture}'.", nameof(kind)); }
    }

    public IDisposable? OwnModuleIfForeign() => OwnModuleIfForeignCore(services, context, id);

    public IDisposable? ModuleOf(BrainId targetBrain)
    {
        if (targetBrain == id.Brain) { return null; }
        var edge = services?.GetService<EdgeAuthority>();
        return edge?.Enter(edge.Module(AIModule.ModuleName, targetBrain));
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
            throw new ClaimRequiredException(CapabilityDecision.RequireClaim(BrainCapability.AssistantTurn,
                $"You've reached the {ephemeral.MaxTrialTurns}-turn trial limit. Sign in to claim this workspace and continue your conversation without losing anything.",
                id.FullKey(), CapabilityDecision.TrialTurnsExhaustedCode, remainingTurns: 0));
        }
    }

    public ContractState ToContractState(ConversationState s, ConversationId convId, Dictionary<string, DateTimeOffset> presence, IReadOnlyDictionary<string, ConversationReplyBuffer>? replies = null, LoggedEntry[]? hydratedLog = null)
    {
        var activeRun = s.ActiveRun is { } active && replies is not null && replies.TryGetValue(active.RunId, out var liveBuf) && liveBuf.Visible.Length > (active.Reply?.Length ?? 0) ? active with { Reply = liveBuf.Visible } : s.ActiveRun;
        var effectiveLog = hydratedLog ?? s.Log;
        return new(convId, s.Revision, [.. s.Participants], [.. effectiveLog.Select(static l => l.Entry)], activeRun, [.. s.Runs], s.Blocked,
            s.TrustPosture == ThreadTrustPosture.CrossBrainShared ? [] : [.. s.Agents.SelectMany(static a => a.Definition.Contexts).Distinct(StringComparer.Ordinal)])
        {
            Replacing = s.Replacing, TrustPosture = s.TrustPosture, Kind = s.Kind, Title = s.Title, LeadAgentId = s.LeadAgentId,
            PinnedScreens = s.PinnedScreens, PresentAccounts = ActivePresence(presence), SeatedAgents = ProjectAgents(s), HandoffLimitNotice = s.HandoffLimitNotice, Archived = s.Archived,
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
            if (!(list is null ? existing.Contains(addition) : list.Contains(addition))) { list ??= [.. existing]; list.Add(addition); }
        }
        return list is null ? existing : [.. list];
    }

    public static string LatestPreview(ConversationState state)
    {
        for (var i = state.Log.Length - 1; i >= 0; i--)
        {
            if (state.Log[i].Entry is Said { Visible: Visibility.Everyone, Deleted: false } said && !string.IsNullOrWhiteSpace(said.Text)) { return Threads.PreviewFrom(said.Text) ?? ""; }
        }
        return "";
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

    public async Task<(ConversationState NextState, bool Announce)?> TryImportLegacyAsync(ConversationState state, AccountId callerAccount)
    {
        if (state.Imported || state.TrustPosture == ThreadTrustPosture.CrossBrainShared || MigrationService is not { } svc) { return null; }
        var migrated = await svc.MigrateLegacyAgentAsync(id, callerAccount);
        if (migrated.Status == ConversationMigrationStatus.Failed) { return null; }
        var next = migrated.Status == ConversationMigrationStatus.NothingToMigrate ? state with { Imported = true }
            : ConversationMigrationService.ApplyToState(state, migrated, callerAccount, DefaultAgentId, 64) with { PostureLocked = true };
        return (next, migrated.Status == ConversationMigrationStatus.Migrated);
    }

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

    public async Task<ConversationView> BuildViewAsync(ConversationState state, ConversationId convId, Dictionary<string, DateTimeOffset> presence, IReadOnlyDictionary<string, ConversationReplyBuffer> replies, long? sinceRevision, bool isOwner, string ownerAccount)
    {
        var viewerAccount = isOwner ? ownerAccount : await Room.RequireSeat(state, requireEditor: false);
        var blocked = state.Blocked || (isOwner && await ActiveInterruptReasonAsync(state) is not null);
        var combinedLog = await ConversationCasPageStore.LoadCombinedLogAsync(state, id.Brain, CasStore, sinceRevision);
        var contract = ToContractState(state, convId, presence, replies, combinedLog) with { Blocked = blocked };
        var entries = ConversationLog.Visible(combinedLog, sinceRevision, owner: isOwner).Select(e => ResolveSenderForViewer(e, viewerAccount)).ToArray();
        var view = contract.ToView(entries);
        return isOwner ? view : view with { Active = null, Runs = [], Blocked = false, Contexts = [] };
    }

    internal static Caller HostCaller(EdgeAuthority edge, string principal, string account, NeuronId thread)
        => edge.RelayedPerson(principal, account, thread.Brain, via: thread, inside: true);

    private static IDisposable? OwnModuleIfForeignCore(IServiceProvider? services, INeuronContext context, NeuronId id)
    {
        if (context.Caller is { Brain: var b } && b == id.Brain) { return null; }
        var edge = services?.GetService<EdgeAuthority>();
        return edge?.Enter(edge.Module(IConversation.Type, id.Brain));
    }
}
