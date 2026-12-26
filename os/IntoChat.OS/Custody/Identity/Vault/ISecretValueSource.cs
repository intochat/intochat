
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;

namespace IntoChat.Capabilities.Secrets;

[Internal]
public interface ISecretValueSource
{
    ValueTask<IReadOnlyList<string>> CurrentValues(CancellationToken cancellationToken);
}
