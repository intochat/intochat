using IntoChat.OS.Access;

namespace IntoChat.OS.Capabilities.Identity;

[Internal]
public interface ISignInHandler
{
    Task SignedIn(Member member, CancellationToken cancellationToken);
}
