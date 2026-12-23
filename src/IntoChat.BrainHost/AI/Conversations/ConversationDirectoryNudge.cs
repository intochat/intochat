using IntoChat.Access;
using IntoChat.Chat;
using IntoChat.Components;
using IntoChat.Modules.Apps;
using IntoChat.Neurons;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.Modules.AI.Conversations;

internal sealed partial class ConversationDirectoryNudge(
    IServiceProvider? services,
    INeuronContext context,
    IBrain brain,
    NeuronId id,
    Func<IDisposable?> ownModuleIfForeign,
    ILogger logger)
{
    public Task SendToShelfAsync(BrainId targetBrain, Signal signal)
        => ChatRuntimeDispatcher.DispatchAsync(services, ChatDefaults.ShelfId(targetBrain), signal);

    public async Task<string?> ResolveHostDisplayNameAsync()
    {
        if (context.ClassOf("os.profile") is not null)
        {
            try
            {
                using var own = ownModuleIfForeign();
                var profile = await brain.Get<IProfile>(new NeuronId(id.Brain, "os.profile", "profile")).Read();
                if (!string.IsNullOrWhiteSpace(profile.DisplayName) && !string.Equals(profile.DisplayName, "User", StringComparison.Ordinal))
                {
                    return profile.DisplayName.Trim();
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { WarnReadingHostProfile(logger, ex); }
        }

        if (services?.GetService<IBrainOwners>() is { } owners && await owners.OwnerAccount(id.Brain) is { Length: > 0 } hostAccount)
        {
            return hostAccount.Trim();
        }

        return null;
    }

    public async Task NudgeDirectoriesAsync(ConversationState state)
    {
        var preview = ConversationSupport.LatestPreview(state);
        if (context.ClassOf(ChatDefaults.ShelfNeuronType) is not null)
        {
            try
            {
                using var own = ownModuleIfForeign();
                using var hop = ChatRuntimeDispatcher.EnterHop(services, id, context.ClassOf(id.Type));
                await SendToShelfAsync(id.Brain, new RelayChatRevisionChanged(id, state.Revision, preview));
            }
            catch (UnauthorizedAccessException refused) { WarnHostDirectoryRefusedChange(logger, refused); }
        }

        if (state.Members.Length == 0) { return; }
        using (EnterHostRelayScope(await ResolveHostRelayCallerAsync()))
        {
            foreach (var member in state.Members)
            {
                try { await SendToShelfAsync(member.Brain, new RelayChatRevisionChanged(id, state.Revision, preview)); }
                catch (UnauthorizedAccessException refused) { WarnParticipantDirectoryRefusedChange(logger, refused); }
            }
        }
    }

    public async Task NotifyInviteAsync(BrainId targetBrain, string? title, ThreadKind kind)
    {
        using (targetBrain == id.Brain
            ? ChatRuntimeDispatcher.EnterHop(services, id, context.ClassOf(id.Type))
            : EnterHostRelayScope(await ResolveHostRelayCallerAsync()))
        {
            await SendToShelfAsync(targetBrain, new RelayChatInvite(id, title, kind));
        }
    }

    public async Task NotifyRemovedAsync(BrainId targetBrain)
    {
        using (EnterHostRelayScope(await ResolveHostRelayCallerAsync()))
        {
            await SendToShelfAsync(targetBrain, new RelayChatRemoved(id));
        }
    }

    public async Task NotifyCallActivityAsync(
        ConversationState state, BrainId callerBrain, string roomId, bool active, bool videoEnabled, string? hostBrain = null)
    {
        if (context.ClassOf(ChatDefaults.ShelfNeuronType) is not null && callerBrain != id.Brain)
        {
            try
            {
                using var own = ownModuleIfForeign();
                using var hop = ChatRuntimeDispatcher.EnterHop(services, id, context.ClassOf(id.Type));
                await SendToShelfAsync(id.Brain, new RelayChatCallActivity(id, roomId, active, videoEnabled, hostBrain, null));
            }
            catch (Exception refused) when (refused is not OperationCanceledException) { WarnHostDirectoryRefusedCall(logger, refused); }
        }

        if (state.Members.Length == 0) { return; }
        using (EnterHostRelayScope(await ResolveHostRelayCallerAsync()))
        {
            foreach (var member in state.Members.Where(m => m.Brain != callerBrain))
            {
                try { await SendToShelfAsync(member.Brain, new RelayChatCallActivity(id, roomId, active, videoEnabled, hostBrain, null)); }
                catch (Exception refused) when (refused is not OperationCanceledException) { WarnParticipantDirectoryRefusedCall(logger, refused); }
            }
        }
    }

    private async ValueTask<Caller?> ResolveHostRelayCallerAsync()
    {
        if (services?.GetService<CallerAuthority>() is not { } edge) { return null; }
        if (context.Caller is { Brain: var sameBrain } && sameBrain == id.Brain && context.Caller.For is { } samePerson
            && !string.IsNullOrWhiteSpace(samePerson.Principal) && !string.IsNullOrWhiteSpace(samePerson.Account))
        {
            return ConversationSupport.HostCaller(edge, samePerson.Principal, samePerson.Account, id);
        }

        if (services.GetService<IBrainOwners>() is { } owners && await owners.OwnerIdentity(id.Brain) is { } owner)
        {
            return ConversationSupport.HostCaller(edge, owner.Principal, owner.Account, id);
        }

        return ConversationSupport.HostCaller(edge, id.Brain.Value, id.Brain.Value, id);
    }

    private IDisposable? EnterHostRelayScope(Caller? caller)
        => caller is not null && services?.GetService<CallerAuthority>() is { } edge ? edge.Enter(caller) : null;

    [LoggerMessage(Level = LogLevel.Warning, Message = "reading host profile display name for DM invite")]
    private static partial void WarnReadingHostProfile(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "the host's thread directory refused the notice of a change")]
    private static partial void WarnHostDirectoryRefusedChange(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "a participant's thread directory refused the notice of a change")]
    private static partial void WarnParticipantDirectoryRefusedChange(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "the host's thread directory refused the call activity notice")]
    private static partial void WarnHostDirectoryRefusedCall(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "a participant's thread directory refused the call activity notice")]
    private static partial void WarnParticipantDirectoryRefusedCall(ILogger logger, Exception exception);
}
