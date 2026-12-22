using DigitalBrain.Access;

namespace DigitalBrain.Capabilities.Secrets;

[Capability("secrets", 1)]
[DigitalBrain.Brains.RequiresCapability(DigitalBrain.Brains.BrainCapability.DurableSecrets)]
[Internal]
public interface ISecrets
{
    Task<SecretRef> Set(string name, string label, string value, CancellationToken cancellationToken = default);

    Task Remove(string name, CancellationToken cancellationToken = default);

    Task<string> Resolve(SecretRef secret, CancellationToken cancellationToken = default);

    Task<SealedSecret> Seal(string context, ReadOnlyMemory<byte> plaintext, CancellationToken cancellationToken = default);

    Task<byte[]> Open(string context, SealedSecret sealedSecret, CancellationToken cancellationToken = default);

    Task<SecretRef> Named(string name, CancellationToken cancellationToken = default);
}
