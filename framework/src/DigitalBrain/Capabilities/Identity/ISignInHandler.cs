using DigitalBrain.Access;

namespace DigitalBrain.Capabilities.Identity;

[Internal]
public interface ISignInHandler
{
    Task SignedIn(Member member, CancellationToken cancellationToken);
}
