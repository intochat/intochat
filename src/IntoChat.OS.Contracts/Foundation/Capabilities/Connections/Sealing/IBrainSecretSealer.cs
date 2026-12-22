using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Access;

namespace DigitalBrain.Capabilities.Connections.Sealing;

[Internal]
public interface IBrainSecretSealer
{
    Task<SealedSecret> Seal(string brainId, string name, string plaintext);
    Task<string> Open(string brainId, SealedSecret secret);
}

public static class BrainSeal
{
    public const string KeyPrefix = "brain:";

    public const string KeyPrefixV2 = "brain2:";

    public static string KeyId(string brainId) => KeyPrefixV2 + brainId;

    public static bool IsBrainSealed(SealedSecret secret)
        => secret?.KeyId is { } keyId
            && (keyId.StartsWith(KeyPrefixV2, StringComparison.Ordinal)
                || keyId.StartsWith(KeyPrefix, StringComparison.Ordinal));
}
