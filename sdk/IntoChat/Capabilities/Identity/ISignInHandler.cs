using IntoChat.Access;

namespace IntoChat.Capabilities.Identity;

[Internal]
public interface ISignInHandler
{
    Task SignedIn(Member member, CancellationToken cancellationToken);
}
