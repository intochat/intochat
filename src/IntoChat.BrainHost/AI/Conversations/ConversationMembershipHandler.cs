using IntoChat.Capabilities.Identity;
using IntoChat.Chat;
using IntoChat.Components;
using IntoChat.Modules.AI.Agents;
using IntoChat.Modules.AI.Agents.Context.Signals;
using IntoChat.UI;
using IntoChat.Units;

namespace IntoChat.Modules.AI.Conversations;

internal sealed class ConversationMembershipHandler(ConversationNeuron grain, ConversationTurnService turnService)
{
    private const int MaxSayCharacters = 32_000;
    private ConversationState State => grain.StateValue;
    private ConversationSupport Sup => grain.Sup;

    public async Task ConfigureAsync(ThreadTrustPosture posture, ThreadKind kind, string? title, string? leadAgentId)
    {
        grain.RequireSameBrainAccess();
        ConversationSupport.ValidateKindMatchesPosture(posture, kind);
        if (ConversationSupport.IsPostureLocked(State) && State.TrustPosture != posture)
        {
            throw new InvalidOperationException($"ThreadTrustPosture is immutable after creation and cannot be changed from '{State.TrustPosture}' to '{posture}'.");
        }

        await grain.CommitStateAsync(State with
        {
            TrustPosture = posture,
            Kind = kind,
            PostureLocked = true,
            Title = string.IsNullOrWhiteSpace(title) ? State.Title : title.Trim(),
            LeadAgentId = string.IsNullOrWhiteSpace(leadAgentId) ? State.LeadAgentId : leadAgentId.Trim(),
        }, announce: false);
    }

    public async Task SeatAsync(string agentId, AgentDefinition definition)
    {
        grain.RequireSameBrainAccess();
        string[] contextsToWire = [];
        if (ConversationSupport.PrepareSeat(State, agentId, definition, grain.RequireCallerIdentity().HumanPresent) is { } next)
        {
            await grain.CommitStateAsync(next, announce: true);
            contextsToWire = next.Agents.SelectMany(static a => a.Definition.Contexts).Distinct(StringComparer.Ordinal).ToArray();
        }

        if (grain.NeuronContextValue.ClassOf("agent-context") is not null)
        {
            foreach (var key in contextsToWire)
            {
                await grain.NeuronContextValue.Wires.Ensure<ContextUpdated>(ConversationSupport.NormalizeContextNeuronId(grain.NeuronIdValue.Brain, key));
            }
        }
    }

    public async Task InviteAsync(AccountId friend, BrainId? friendBrain, Role role)
    {
        grain.RequireSameBrainAccess();
        var (next, invitedBrain) = await Sup.Room.InviteAsync(State, friend, friendBrain, role);
        await grain.CommitStateAsync(next, announce: false);
        var title = State.Title;
        var kind = State.Kind;
        if (kind == ThreadKind.DirectPerson && invitedBrain != grain.NeuronIdValue.Brain)
        {
            title = await Sup.Room.ResolveHostDisplayNameAsync() ?? title;
        }

        await Sup.Room.NotifyInviteAsync(invitedBrain, title, kind);
    }

    public async Task RemoveMemberAsync(AccountId account)
    {
        grain.RequireSameBrainAccess();
        ArgumentException.ThrowIfNullOrWhiteSpace(account.Value);
        var removedBrain = State.Members.FirstOrDefault(member => string.Equals(member.Account, account.Value, StringComparison.Ordinal))?.Brain;
        if (await Sup.Room.RevokeMemberAsync(State, account.Value) is { } next)
        {
            await grain.CommitStateAsync(next, announce: true);
        }

        if (removedBrain is { } brain && brain != grain.NeuronIdValue.Brain)
        {
            await Sup.Room.NotifyRemovedAsync(brain);
        }

        await Sup.Room.NudgeDirectoriesAsync(State);
    }

    public async Task PinAsync(string screenType, string screenKey)
    {
        grain.RequireSameBrainAccess();
        if (await Sup.Room.PinAsync(State, screenType, screenKey) is { } next)
        {
            await grain.CommitStateAsync(next, announce: true);
            await Sup.Room.NudgeDirectoriesAsync(State);
        }
    }

    public async Task<PublishedView> ActAsync(string screenType, string screenKey, Command command)
    {
        var view = await Sup.Room.ActAsync(State, screenType, screenKey, command);
        await grain.CommitStateAsync(State, announce: true);
        await Sup.Room.NudgeDirectoriesAsync(State);
        return view;
    }

    public async Task LeaveAsync()
    {
        var account = await Sup.Room.RequireSeat(State, requireEditor: false);
        grain.Presence.Remove(account);
        if (grain.IsSameBrain()) { return; }
        if (await Sup.Room.RevokeMemberAsync(State, account) is { } next)
        {
            await grain.CommitStateAsync(next, announce: true);
        }

        await Sup.Room.NudgeDirectoriesAsync(State);
    }

    public async Task ReactAsync(EntryId target, string emoji, bool remove)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(emoji);
        var clean = emoji.Trim();
        if (clean.Length > ConversationEdits.MaxEmojiCharacters)
        {
            throw new ArgumentException($"Reaction emoji cannot exceed {ConversationEdits.MaxEmojiCharacters} characters.", nameof(emoji));
        }

        await turnService.CommitEntryMutationAsync(target, (said, account) => ConversationEdits.ApplyReactionToSaid(said, clean, account, remove));
    }

    public async Task EditAsync(EntryId target, string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        var trimmed = text.Trim();
        if (trimmed.Length > MaxSayCharacters)
        {
            throw new ArgumentOutOfRangeException(nameof(text), $"Message exceeds the {MaxSayCharacters}-character limit.");
        }

        var masked = await Sup.Mask(trimmed);
        await turnService.CommitEntryMutationAsync(target, (said, account) => ConversationEdits.ApplyEditToSaid(said, masked, account, grain.Clock.GetUtcNow()));
    }
}
