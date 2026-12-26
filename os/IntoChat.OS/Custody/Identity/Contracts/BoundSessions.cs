using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;

namespace IntoChat.Capabilities.Identity;

public sealed class BoundSessions : ISessions, IIdentityProvider
{
    private readonly IIdentitySessionPort _port;
    private readonly Action<string?, CapabilityId, string>? _requirePrivileged;
    private readonly ICallerAmbient _callers;

    public BoundSessions(IIdentitySessionPort port, ICallerAmbient callers, Action<string?, CapabilityId, string>? requirePrivileged = null)
    {
        ArgumentNullException.ThrowIfNull(port);
        ArgumentNullException.ThrowIfNull(callers);
        _port = port;
        _callers = callers;
        _requirePrivileged = requirePrivileged;
    }

    public Task<SessionIssued> Issue(SessionRequest request, CancellationToken cancellationToken = default)
    {
        Privileged(nameof(Issue));
        SessionClaims.Validate(request);
        return _port.Issue(request, cancellationToken);
    }

    public Task End(string sessionId, CancellationToken cancellationToken = default)
    {
        Privileged(nameof(End));
        ArgumentNullException.ThrowIfNull(sessionId);
        return _port.End(sessionId, cancellationToken);
    }

    public Task<Member?> Validate(string sessionId, CancellationToken cancellationToken = default)
    {
        Privileged(nameof(Validate));
        ArgumentNullException.ThrowIfNull(sessionId);
        return _port.Validate(sessionId, cancellationToken);
    }

    public IdentityProviderDescriptor Describe() => _port.Describe();

    private void Privileged(string member)
    {
        var caller = _callers.Current ?? throw new UnauthorizedAccessException("identity@1: the call carries no caller.");
        var id = caller.Actor switch
        {
            Actor.Module module => module.Id,
            Actor.App app => app.Key,
            _ => null,
        };
        _requirePrivileged?.Invoke(id, Capability.Identity.V1, member);
    }
}
