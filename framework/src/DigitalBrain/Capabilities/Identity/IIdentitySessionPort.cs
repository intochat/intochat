using DigitalBrain.Capabilities;
using DigitalBrain.Access;

namespace DigitalBrain.Capabilities.Identity;

[Internal]
public interface IIdentitySessionPort
{
    Task<SessionIssued> Issue(SessionRequest request, CancellationToken cancellationToken);

    Task End(string sessionId, CancellationToken cancellationToken);

    Task<Member?> Validate(string sessionId, CancellationToken cancellationToken);

    IdentityProviderDescriptor Describe();
}
