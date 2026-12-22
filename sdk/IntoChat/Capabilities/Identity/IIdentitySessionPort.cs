using IntoChat.Access;

namespace IntoChat.Capabilities.Identity;

[Internal]
public interface IIdentitySessionPort
{
    Task<SessionIssued> Issue(SessionRequest request, CancellationToken cancellationToken);

    Task End(string sessionId, CancellationToken cancellationToken);

    Task<Member?> Validate(string sessionId, CancellationToken cancellationToken);

    IdentityProviderDescriptor Describe();
}
