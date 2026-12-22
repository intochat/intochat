
using DigitalBrain.Access;

namespace DigitalBrain.Capabilities.Secrets;

[Internal]
public interface ISecretRedactor
{
    ValueTask<string?> Redact(string? text, CancellationToken cancellationToken);

    ValueTask<int> TailLength(CancellationToken cancellationToken);
}
