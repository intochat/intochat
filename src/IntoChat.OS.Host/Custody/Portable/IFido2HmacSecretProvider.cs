namespace IntoChat.OS.Host.Custody.Portable;

public sealed record Fido2EnrollmentCredential(
    byte[] CredentialId,
    byte[] PublicKeyBytes,
    string DevicePath);

/// <summary>
/// CTAP2 FIDO2 <c>hmac-secret</c> (<c>0x02 authenticatorGetAssertion</c>) hardware token port
/// used by <see cref="PortableFido2Argon2Custody"/> to combine a physical YubiKey / SoloKey / Nitrokey
/// secret with the owner's high-memory <c>Argon2id</c> passphrase without motherboard TPM lock-in.
/// </summary>
public interface IFido2HmacSecretProvider
{
    Fido2EnrollmentCredential EnrollCredential(string rpId, ReadOnlySpan<byte> pin);

    byte[] GetHmacSecret32(string rpId, ReadOnlySpan<byte> credentialId, ReadOnlySpan<byte> salt32, ReadOnlySpan<byte> pin);
}
