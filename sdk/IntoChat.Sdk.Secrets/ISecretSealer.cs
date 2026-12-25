using IntoChat.Access;
using IntoChat.Capabilities.Secrets;

namespace IntoChat.Capabilities.Connections.Sealing;

[Internal]
public interface ISecretSealer
{
    SealedSecret Seal(string name, string plaintext);

    string Open(SealedSecret secret);

    Task<SealedSecret> Seal(string brainId, string name, string plaintext);

    Task<string> Open(string brainId, SealedSecret secret);

    SealedSecret SealContext(string account, string context, ReadOnlySpan<byte> plaintext);

    byte[] OpenContext(string account, string context, SealedSecret secret);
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
