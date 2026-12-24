using IntoChat.Capabilities.Identity;
using IntoChat.Chat;
using IntoChat.UI;
using IntoChat.Access;
using IntoChat.Modules.AI.Agents;
using IntoChat.Modules.AI.Agents.Context.Signals;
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

        if (contextsToWire.Length > 0 && grain.NeuronContextValue.ClassOf("agent-context") is not null)
        {
            await grain.NeuronContextValue.Wires.EnsureBrainWide([DigitalBrain.Engine.SignalName.Of<ContextUpdated>()]);
        }
    }

    public async Task InviteAsync(AccountId friend, BrainId? friendBrain, Role role)
    {
        grain.RequireSameBrainAccess();
        var (next, targetBrain) = await Sup.Room.InviteAsync(State, friend, friendBrain, role);
        await grain.CommitStateAsync(next, announce: false);
        if (targetBrain != grain.NeuronIdValue.Brain)
        {
            var title = next.Kind == ThreadKind.DirectPerson
                ? await ResolveHostAccountTitleAsync()
                : next.Title;
            await grain.RelayToMemberShelfAsync(
                targetBrain,
                new RelayChatInvite(grain.NeuronIdValue, title, next.Kind));
        }
    }

    public async Task RemoveMemberAsync(AccountId account)
    {
        grain.RequireSameBrainAccess();
        ArgumentException.ThrowIfNullOrWhiteSpace(account.Value);
        var cleanAccount = account.Value.Trim();
        var removed = State.Members.FirstOrDefault(m => string.Equals(m.Account, cleanAccount, StringComparison.Ordinal));
        if (await Sup.Room.RevokeMemberAsync(State, account.Value) is { } next)
        {
            await grain.CommitStateAsync(next, announce: true);
            if (removed is { Brain: var removedBrain } && removedBrain != grain.NeuronIdValue.Brain)
            {
                await grain.RelayToMemberShelfAsync(removedBrain, new RelayChatRemoved(grain.NeuronIdValue));
            }
        }
    }

    private async Task<string> ResolveHostAccountTitleAsync()
    {
        if (grain.Services?.GetService(typeof(IBrainOwners)) is IBrainOwners owners
            && await owners.OwnerAccount(grain.NeuronIdValue.Brain) is { Length: > 0 } ownerAccount)
        {
            return ownerAccount;
        }

        return grain.CallerAccountId().Value;
    }

    public async Task PinAsync(string screenType, string screenKey)
    {
        grain.RequireSameBrainAccess();
        if (await Sup.Room.PinAsync(State, screenType, screenKey) is { } next)
        {
            await grain.CommitStateAsync(next, announce: true);
        }
    }

    public async Task<PublishedView> ActAsync(string screenType, string screenKey, Command command)
    {
        var view = await Sup.Room.ActAsync(State, screenType, screenKey, command);
        await grain.CommitStateAsync(State, announce: true);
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
