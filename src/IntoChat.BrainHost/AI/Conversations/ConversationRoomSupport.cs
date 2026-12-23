using IntoChat.Access;
using IntoChat.Capabilities.Identity;
using IntoChat.Chat;
using IntoChat.Components;
using IntoChat.Modules.Apps;
using IntoChat.Neurons;
using IntoChat.UI;
using IntoChat.Units;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.Modules.AI.Conversations;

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
        if (requireEditor && member.Role != Role.Editor) { throw new UnauthorizedAccessException($"Thread '{id.Key}' requires Editor role for this action."); }
        return account;
    }

    public async Task SyncPersistedOffersAsync(ConversationState state, CancellationToken ct)
    {
        if (state.TrustPosture != ThreadTrustPosture.CrossBrainShared || state.Members.Length == 0 || services?.GetService<IBrainOwners>() is not { } owners || services?.GetService<IResourceGrantStore>() is not { } grants) { return; }
        var ownerAccount = await owners.OwnerAccount(id.Brain, ct);
        var now = context.Time.GetUtcNow();
        foreach (var m in state.Members)
        {
            if (string.IsNullOrWhiteSpace(m.Account) || string.Equals(m.Account, ownerAccount, StringComparison.Ordinal)) { continue; }
            try
            {
                var grantee = new AccountId(m.Account);
                if (await grants.GetRoleAsync(id, grantee, ct) is null)
                {
                    await grants.GrantAsync(new ResourceGrant(id.Brain, id, grantee, ToAccessRole(m.Role), now), ct);
                }
            }
            catch (UnauthorizedAccessException error) { WarnMemberOfferRefused(logger, error); }
        }
    }

    public Task<string?> ResolveHostDisplayNameAsync() => _nudge.ResolveHostDisplayNameAsync();
    public Task NudgeDirectoriesAsync(ConversationState state) => _nudge.NudgeDirectoriesAsync(state);
    public Task NotifyInviteAsync(BrainId targetBrain, string? title, ThreadKind kind) => _nudge.NotifyInviteAsync(targetBrain, title, kind);
    public Task NotifyRemovedAsync(BrainId targetBrain) => _nudge.NotifyRemovedAsync(targetBrain);
    public Task NotifyCallActivityAsync(ConversationState state, BrainId callerBrain, string roomId, bool active, bool videoEnabled, string? hostBrain = null)
        => _nudge.NotifyCallActivityAsync(state, callerBrain, roomId, active, videoEnabled, hostBrain);

    public async Task<(ConversationState NextState, BrainId TargetBrain)> InviteAsync(ConversationState state, AccountId friend, BrainId? friendBrain, Role role)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(friend.Value);
        if (state.TrustPosture != ThreadTrustPosture.CrossBrainShared) { throw new UnauthorizedAccessException("OwnerTrusted conversations cannot invite external friends; create a CrossBrainShared thread instead."); }
        if (friendBrain is not { } targetBrain || string.IsNullOrWhiteSpace(targetBrain.Value)) { throw new ArgumentException("Inviting a friend to a CrossBrainShared thread requires their BrainId.", nameof(friendBrain)); }

        var account = friend.Value.Trim();
        await context.Wires.Ensure<FriendRemoved>(FriendsDefaults.Id(id.Brain.Value));
        if (services?.GetService<IResourceGrantStore>() is { } grants)
        {
            var now = context.Time.GetUtcNow();
            var grantee = new AccountId(account);
            var accessRole = ToAccessRole(role);
            await grants.GrantAsync(new ResourceGrant(id.Brain, id, grantee, accessRole, now));
            foreach (var p in state.PinnedScreens)
            {
                await grants.GrantAsync(new ResourceGrant(id.Brain, new NeuronId(id.Brain, p.ScreenType, p.ScreenKey), grantee, accessRole, now));
            }
        }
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
        if (services?.GetService<IResourceGrantStore>() is { } grants)
        {
            var now = context.Time.GetUtcNow();
            foreach (var m in state.Members)
            {
                await grants.GrantAsync(new ResourceGrant(id.Brain, screenId, new AccountId(m.Account), ToAccessRole(m.Role), now));
            }
        }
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
        if (services?.GetService<IResourceGrantStore>() is { } grants)
        {
            var grantee = new AccountId(account);
            await grants.RevokeAsync(id.Brain, id, grantee);
            foreach (var p in state.PinnedScreens)
            {
                await grants.RevokeAsync(id.Brain, new NeuronId(id.Brain, p.ScreenType, p.ScreenKey), grantee);
            }
        }
        if (state.Members.All(m => !string.Equals(m.Account, account, StringComparison.Ordinal))) { return null; }
        return state with
        {
            Members = [.. state.Members.Where(m => !string.Equals(m.Account, account, StringComparison.Ordinal))],
            Participants = [.. state.Participants.Where(p => p is not Participant.Human h || !string.Equals(h.Account.Value, account, StringComparison.Ordinal))],
        };
    }

    private static AccessRole ToAccessRole(Role role) => role == Role.Editor ? AccessRole.Editor : AccessRole.Viewer;

    private void RequirePinnableScreen(string screenType)
        => SharedRoomAgentPolicy.ValidateShareableScreenClass(screenType, context.ClassOf(screenType), $"thread '{id.Key}'");

    private async Task<bool> IsFriendAsync(string account)
    {
        if (services?.GetService<IFriendCheck>() is not { } roster) { return false; }
        var edge = services.GetService<CallerAuthority>();
        using var module = edge?.Enter(edge.Module(ChatDefaults.ThreadNeuronType, id.Brain));
        return await roster.IsFriend(id.Brain, account);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "conversation member offer refused")]
    private static partial void WarnMemberOfferRefused(ILogger logger, Exception exception);
}
