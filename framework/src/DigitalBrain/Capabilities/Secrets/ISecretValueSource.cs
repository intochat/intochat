
using DigitalBrain.Access;

namespace DigitalBrain.Capabilities.Secrets;

[Internal]
public interface ISecretValueSource
{
    ValueTask<IReadOnlyList<string>> CurrentValues(CancellationToken cancellationToken);
}
