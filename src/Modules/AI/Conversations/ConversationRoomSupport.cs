using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Components;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using DigitalBrain.Units;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Identity.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Conversations;

internal sealed partial class ConversationRoomSupport(
    IServiceProvider? services,
    INeuronContext context,
    IBrain brain,
    NeuronId id,
    Func<IDisposable?> ownModuleIfForeign,
    ILogger logger)
{
    private readonly ConversationDirectoryNudge _nudge = new(services, context, brain, id, ownModuleIfForeign, logger);

    public async Task<string> RequireSeat(ConversationState state, bool requireEditor)
    {
        var caller = context.Caller ?? throw new UnauthorizedAccessException($"{id}: the call carries no caller.");
        if (caller.Brain == id.Brain) { return caller.For?.Account ?? id.Brain.Value; }
        if (state.TrustPosture != ThreadTrustPosture.CrossBrainShared) { throw new UnauthorizedAccessException($"Thread '{id.Key}' admits only its owner."); }
        var account = caller.For?.Account;
        if (string.IsNullOrEmpty(account)) { throw new UnauthorizedAccessException($"Thread '{id.Key}' admits its host and the friends its host invited."); }
        var member = state.Members.FirstOrDefault(m => string.Equals(m.Account, account, StringComparison.Ordinal) && m.Brain == caller.Brain);
        if (member is null || !await IsFriendAsync(account)) { throw new UnauthorizedAccessException($"Thread '{id.Key}' admits its host and the friends its host invited."); }
        if (requireEditor && member.Role != DigitalBrain.Components.Role.Editor) { throw new UnauthorizedAccessException($"Thread '{id.Key}' requires Editor role for this action."); }
        return account;
    }

    public async Task SyncPersistedOffersAsync(ConversationState state, CancellationToken ct)
    {
        if (state.TrustPosture != ThreadTrustPosture.CrossBrainShared || state.Members.Length == 0 || services?.GetService<IBrainOwners>() is not { } owners) { return; }
        var ownerAccount = await owners.OwnerAccount(id.Brain, ct);
        foreach (var m in state.Members)
        {
            if (string.IsNullOrWhiteSpace(m.Account) || string.Equals(m.Account, ownerAccount, StringComparison.Ordinal)) { continue; }
            try { if (await context.Offers.RoleOf(id, m.Account, ct) is null) { await context.Offers.Offer(id, m.Account, m.Role, ct); } }
            catch (UnauthorizedAccessException error) { WarnMemberOfferRefused(logger, error); }
        }
    }

    public IThreadDirectory DirectoryOf(BrainId targetBrain) => _nudge.DirectoryOf(targetBrain);
    public Task<string?> ResolveHostDisplayNameAsync() => _nudge.ResolveHostDisplayNameAsync();
    public Task NudgeDirectoriesAsync(ConversationState state) => _nudge.NudgeDirectoriesAsync(state);
    public Task NotifyCallActivityAsync(ConversationState state, BrainId callerBrain, string roomId, bool active, bool videoEnabled, string? hostBrain = null)
        => _nudge.NotifyCallActivityAsync(state, callerBrain, roomId, active, videoEnabled, hostBrain);

    public async Task<(ConversationState NextState, BrainId TargetBrain)> InviteAsync(ConversationState state, AccountId friend, BrainId? friendBrain, DigitalBrain.Components.Role role)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(friend.Value);
        if (state.TrustPosture != ThreadTrustPosture.CrossBrainShared) { throw new UnauthorizedAccessException("OwnerTrusted conversations cannot invite external friends; create a CrossBrainShared thread instead."); }
        if (friendBrain is not { } targetBrain || string.IsNullOrWhiteSpace(targetBrain.Value)) { throw new ArgumentException("Inviting a friend to a CrossBrainShared thread requires their BrainId.", nameof(friendBrain)); }

        var account = friend.Value.Trim();
        await context.Wires.Ensure<FriendRemoved>(FriendsDefaults.Id(id.Brain.Value));
        await context.Offers.Offer(id, account, role);
        foreach (var p in state.PinnedScreens) { await context.Offers.Offer(new NeuronId(id.Brain, p.ScreenType, p.ScreenKey), account, role); }
        var members = state.Members.Where(m => !string.Equals(m.Account, account, StringComparison.Ordinal)).Append(new SeatedMember(account, targetBrain, role)).ToArray();
        return (state with { PostureLocked = true, Members = members, Participants = ConversationSupport.WithParticipants(state.Participants, new Participant.Human(new AccountId(account))) }, targetBrain);
    }

    public async Task<ConversationState?> PinAsync(ConversationState state, string screenType, string screenKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(screenType);
        ArgumentException.ThrowIfNullOrWhiteSpace(screenKey);
        var type = screenType.Trim();
        var key = screenKey.Trim();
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
        var type = screenType.Trim();
        var key = screenKey.Trim();
        if (!state.PinnedScreens.Any(p => p.ScreenType == type && p.ScreenKey == key)) { throw new ActivationRefusedException(ActivationRefusedException.UnknownChild, $"Screen '{type}/{key}' is not pinned in thread '{id.Key}'."); }
        RequirePinnableScreen(type);
        var screen = brain.Get<IScreen>(new NeuronId(id.Brain, type, key));
        await screen.Dispatch(command);
        return await screen.Read() ?? throw new InvalidOperationException($"Pinned screen '{type}/{key}' produced no published view.");
    }

    public async Task<ConversationState?> RevokeMemberAsync(ConversationState state, string account)
    {
        using var _ = ownModuleIfForeign();
        await context.Offers.Revoke(id, account);
        foreach (var p in state.PinnedScreens) { await context.Offers.Revoke(new NeuronId(id.Brain, p.ScreenType, p.ScreenKey), account); }
        if (state.Members.All(m => !string.Equals(m.Account, account, StringComparison.Ordinal))) { return null; }
        return state with
        {
            Members = [.. state.Members.Where(m => !string.Equals(m.Account, account, StringComparison.Ordinal))],
            Participants = [.. state.Participants.Where(p => p is not Participant.Human h || !string.Equals(h.Account.Value, account, StringComparison.Ordinal))],
        };
    }

    private void RequirePinnableScreen(string screenType)
        => SharedRoomAgentPolicy.ValidateShareableScreenClass(screenType, context.ClassOf(screenType), $"thread '{id.Key}'");

    private async Task<bool> IsFriendAsync(string account)
    {
        if (services?.GetService<IFriendCheck>() is not { } roster) { return false; }
        var edge = services.GetService<EdgeAuthority>();
        using var module = edge?.Enter(edge.Module(IConversation.Type, id.Brain));
        return await roster.IsFriend(id.Brain, account);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "conversation member offer refused")]
    private static partial void WarnMemberOfferRefused(ILogger logger, Exception exception);
}
