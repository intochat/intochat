
using IntoChat.Access;

namespace IntoChat.Capabilities.Secrets;

[Internal]
public interface ISecretValueSource
{
    ValueTask<IReadOnlyList<string>> CurrentValues(CancellationToken cancellationToken);
}
