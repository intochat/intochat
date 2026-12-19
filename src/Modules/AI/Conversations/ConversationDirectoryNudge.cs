using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Components;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Identity.Contracts;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Conversations;

internal sealed partial class ConversationDirectoryNudge(
    IServiceProvider? services,
    INeuronContext context,
    IBrain brain,
    NeuronId id,
    Func<IDisposable?> ownModuleIfForeign,
    ILogger logger)
{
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
        if (context.ClassOf(Threads.Type) is not null)
        {
            try { using var own = ownModuleIfForeign(); await DirectoryOf(id.Brain).Changed(id, state.Revision, preview); }
            catch (UnauthorizedAccessException refused) { WarnHostDirectoryRefusedChange(logger, refused); }
        }

        if (state.Members.Length == 0) { return; }
        using (EnterHostRelayScope(await ResolveHostRelayCallerAsync()))
        {
            foreach (var member in state.Members)
            {
                try { await DirectoryOf(member.Brain).Changed(id, state.Revision, preview); }
                catch (UnauthorizedAccessException refused) { WarnParticipantDirectoryRefusedChange(logger, refused); }
            }
        }
    }

    public async Task NotifyCallActivityAsync(ConversationState state, BrainId callerBrain, string roomId, bool active, bool videoEnabled, string? hostBrain = null)
    {
        if (context.ClassOf(Threads.Type) is not null && callerBrain != id.Brain)
        {
            try { using var own = ownModuleIfForeign(); await DirectoryOf(id.Brain).CallActivity(id, roomId, active, videoEnabled, hostBrain: hostBrain, callerName: null); }
            catch (Exception refused) when (refused is not OperationCanceledException) { WarnHostDirectoryRefusedCall(logger, refused); }
        }

        if (state.Members.Length == 0) { return; }
        using (EnterHostRelayScope(await ResolveHostRelayCallerAsync()))
        {
            foreach (var member in state.Members.Where(m => m.Brain != callerBrain))
            {
                try { await DirectoryOf(member.Brain).CallActivity(id, roomId, active, videoEnabled, hostBrain: hostBrain, callerName: null); }
                catch (Exception refused) when (refused is not OperationCanceledException) { WarnParticipantDirectoryRefusedCall(logger, refused); }
            }
        }
    }

    private async ValueTask<Caller?> ResolveHostRelayCallerAsync()
    {
        if (services?.GetService<EdgeAuthority>() is not { } edge) { return null; }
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
        => caller is not null && services?.GetService<EdgeAuthority>() is { } edge ? edge.Enter(caller) : null;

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
