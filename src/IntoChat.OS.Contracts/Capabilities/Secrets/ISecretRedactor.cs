
using IntoChat.OS.Access;

namespace IntoChat.OS.Capabilities.Secrets;

[Internal]
public interface ISecretRedactor
{
    ValueTask<string?> Redact(string? text, CancellationToken cancellationToken);

    ValueTask<int> TailLength(CancellationToken cancellationToken);
}
