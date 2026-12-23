using DigitalBrain;
using IntoChat.Access;
using IntoChat.Capabilities.Identity;
using IntoChat.Chat;
using IntoChat.Components;
using IntoChat.Modules.Apps;
using Microsoft.Extensions.Logging;

namespace IntoChat.Modules.Apps;

internal sealed class ThreadDirectoryRelayAuth(
    BrainId ownBrain,
    Func<bool> isSameBrainCaller,
    Func<Caller?> getCaller,
    IServiceProvider? services,
    Func<string, Exception, Task> faulted,
    ILogger logger)
{
    public bool FromOwnRoster()
        => isSameBrainCaller() && getCaller() is { Inside: true, Via: { } via } && via == FriendsDefaults.Id(ownBrain.Value);

    public IDisposable? OwnModuleIfForeign()
    {
        if (getCaller() is { Brain: var brain } && brain == ownBrain) { return null; }
        var edge = services?.GetService(typeof(CallerAuthority)) as CallerAuthority;
        return edge?.Enter(edge.Module(Threads.Type, ownBrain));
    }

    public async Task<bool> IsFriendAsync(AccountId account)
    {
        if (services?.GetService(typeof(IFriendCheck)) is not IFriendCheck roster) { return false; }
        var edge = services.GetService(typeof(CallerAuthority)) as CallerAuthority;
        using var module = edge?.Enter(edge.Module(Threads.Type, ownBrain));
        return await roster.IsFriend(ownBrain, account.Value);
    }

    public async ValueTask<string?> ResolvePeerAccountAsync(BrainId peerBrain, CancellationToken ct = default)
    {
        if (services?.GetService(typeof(IFriendPeerDirectory)) is not IFriendPeerDirectory peerDirectory) { return null; }
        try
        {
            using var module = OwnModuleIfForeign();
            var account = await peerDirectory.AccountOf(ownBrain, peerBrain, ct);
            return account?.Value;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            await faulted("threads.peer-account", error).ConfigureAwait(true);
            return null;
        }
    }

    public async Task RequireInvitationTo(ConversationInvite invite)
    {
        if (FromOwnRoster()) { return; }
        if (services?.GetService(typeof(IBrainOwners)) is not IBrainOwners owners) { throw FriendRelay.Refused(); }
        var caller = getCaller();
        var (account, brain) = await FriendRelay.Require(caller, ChatDefaults.ThreadNeuronType, owners, ResolvePeerAccountAsync, logger: logger);
        if (brain == ownBrain
            || invite.Brain != brain
            || !string.Equals(invite.By.Value, account, StringComparison.Ordinal)
            || caller?.Via is not { } relay
            || !string.Equals(relay.Key, ChatDefaults.KeyOf(invite.Conversation), StringComparison.Ordinal)
            || !await IsFriendAsync(new AccountId(account)))
        {
            throw FriendRelay.Refused();
        }
    }

    public async Task RequireNoticeOf(NeuronId thread)
    {
        if (getCaller() is not { } caller) { throw FriendRelay.Refused(); }
        if (caller.Via is not { } relay || relay.Brain == ownBrain)
        {
            if (caller.Brain == ownBrain) { return; }
            if (caller.Inside && caller.Via is { } ownThread
                && string.Equals(ownThread.Type, ChatDefaults.ThreadNeuronType, StringComparison.Ordinal)
                && ownThread == thread)
            {
                return;
            }
            throw FriendRelay.Refused();
        }

        if (!caller.Inside || !string.Equals(relay.Type, ChatDefaults.ThreadNeuronType, StringComparison.Ordinal) || relay != thread)
        {
            throw FriendRelay.Refused();
        }

        var host = services?.GetService(typeof(IBrainOwners)) is IBrainOwners owners
            ? await owners.OwnerAccount(relay.Brain)
            : null;
        if (string.IsNullOrEmpty(host)) { host = await ResolvePeerAccountAsync(relay.Brain); }
        if (string.IsNullOrEmpty(host) || !await IsFriendAsync(new AccountId(host)))
        {
            throw FriendRelay.Refused();
        }
    }
}
