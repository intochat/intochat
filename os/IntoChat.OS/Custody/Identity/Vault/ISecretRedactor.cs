
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;

namespace IntoChat.Capabilities.Secrets;

[Internal]
public interface ISecretRedactor
{
    ValueTask<string?> Redact(string? text, CancellationToken cancellationToken);

    ValueTask<int> TailLength(CancellationToken cancellationToken);
}
