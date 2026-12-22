namespace IntoChat.OS.Host.Custody.Portable;

public sealed record Fido2EnrollmentCredential(
    byte[] CredentialId,
    byte[] PublicKeyBytes,
    string DevicePath);

public interface IFido2HmacSecretProvider
{
    Fido2EnrollmentCredential EnrollCredential(string rpId, ReadOnlySpan<byte> pin);

    byte[] GetHmacSecret32(string rpId, ReadOnlySpan<byte> credentialId, ReadOnlySpan<byte> salt32, ReadOnlySpan<byte> pin);
}
