
using IntoChat.OS.Access;

namespace IntoChat.OS.Capabilities.Secrets;

[Internal]
public interface ISecretValueSource
{
    ValueTask<IReadOnlyList<string>> CurrentValues(CancellationToken cancellationToken);
}
