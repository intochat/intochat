using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace IntoChat.OS.Host.Custody.Portable;

public sealed unsafe partial class LinuxLibfido2HmacSecretProvider : IFido2HmacSecretProvider
{
    public Fido2EnrollmentCredential EnrollCredential(string rpId, ReadOnlySpan<byte> pin)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rpId);
        EnsureLinuxAndInitialized();

        var devPath = DiscoverFirstFido2DevicePath();
        var (dev, cred) = AllocateEnrollHandles();
        var pinNull = CreateNullTerminatedSecret(pin);
        try
        {
            return ExecuteEnroll(dev, cred, devPath, rpId, pinNull);
        }
        finally
        {
            if (pinNull is not null)
            {
                CryptographicOperations.ZeroMemory(pinNull);
            }

            Libfido2Native.FidoCredFree(ref cred);
            Libfido2Native.FidoDevFree(ref dev);
        }
    }

    public byte[] GetHmacSecret32(string rpId, ReadOnlySpan<byte> credentialId, ReadOnlySpan<byte> salt32, ReadOnlySpan<byte> pin)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rpId);
        if (credentialId.IsEmpty) { throw new ArgumentException("FIDO2 credentialId is required.", nameof(credentialId)); }
        if (salt32.Length != 32) { throw new ArgumentException("FIDO2 hmac-secret salt must be exactly 32 bytes.", nameof(salt32)); }

        EnsureLinuxAndInitialized();
        var devPath = DiscoverFirstFido2DevicePath();
        var (dev, assertHandle) = AllocateAssertHandles();
        var pinNull = CreateNullTerminatedSecret(pin);
        try { return ExecuteAssert(dev, assertHandle, devPath, rpId, credentialId, salt32, pinNull); }
        finally
        {
            if (pinNull is not null) { CryptographicOperations.ZeroMemory(pinNull); }
            Libfido2Native.FidoAssertFree(ref assertHandle);
            Libfido2Native.FidoDevFree(ref dev);
        }
    }

    private static (nint Dev, nint Cred) AllocateEnrollHandles()
    {
        var dev = Libfido2Native.FidoDevNew();
        if (dev == nint.Zero)
        {
            throw new CryptographicException("libfido2 failed allocating fido_dev_t.");
        }

        var cred = Libfido2Native.FidoCredNew();
        if (cred == nint.Zero)
        {
            Libfido2Native.FidoDevFree(ref dev);
            throw new CryptographicException("libfido2 failed allocating fido_cred_t.");
        }

        return (dev, cred);
    }

    private static (nint Dev, nint AssertHandle) AllocateAssertHandles()
    {
        var dev = Libfido2Native.FidoDevNew();
        if (dev == nint.Zero)
        {
            throw new CryptographicException("libfido2 failed allocating fido_dev_t.");
        }

        var assertHandle = Libfido2Native.FidoAssertNew();
        if (assertHandle == nint.Zero)
        {
            Libfido2Native.FidoDevFree(ref dev);
            throw new CryptographicException("libfido2 failed allocating fido_assert_t.");
        }

        return (dev, assertHandle);
    }

    private static Fido2EnrollmentCredential ExecuteEnroll(nint dev, nint cred, string devPath, string rpId, byte[]? pinNull)
    {
        CheckFido(Libfido2Native.FidoDevOpen(dev, devPath), "fido_dev_open");
        try
        {
            ConfigureCredentialRequest(cred, rpId);
            fixed (byte* pinPtr = pinNull)
            {
                CheckFido(Libfido2Native.FidoDevMakeCred(dev, cred, pinNull is null ? null : pinPtr), "fido_dev_make_cred");
            }

            return ReadEnrollmentCredential(cred, devPath);
        }
        finally
        {
            _ = Libfido2Native.FidoDevClose(dev);
        }
    }

    private static void ConfigureCredentialRequest(nint cred, string rpId)
    {
        CheckFido(Libfido2Native.FidoCredSetType(cred, Libfido2Native.CoseEs256), "fido_cred_set_type");
        Span<byte> clientDataHash = stackalloc byte[32];
        RandomNumberGenerator.Fill(clientDataHash);
        fixed (byte* cdhPtr = clientDataHash)
        {
            CheckFido(Libfido2Native.FidoCredSetClientdataHash(cred, cdhPtr, 32), "fido_cred_set_clientdata_hash");
        }

        CheckFido(Libfido2Native.FidoCredSetRp(cred, rpId, "IntoChat Sovereign OS"), "fido_cred_set_rp");
        Span<byte> userId = stackalloc byte[32];
        RandomNumberGenerator.Fill(userId);
        fixed (byte* uidPtr = userId)
        {
            CheckFido(Libfido2Native.FidoCredSetUser(cred, uidPtr, 32, "owner", "Sovereign Owner", null), "fido_cred_set_user");
        }

        CheckFido(Libfido2Native.FidoCredSetExtensions(cred, Libfido2Native.FidoExtHmacSecret), "fido_cred_set_extensions(HMAC_SECRET)");
    }

    private static Fido2EnrollmentCredential ReadEnrollmentCredential(nint cred, string devPath)
    {
        var idPtr = Libfido2Native.FidoCredIdPtr(cred);
        var idLen = (int)Libfido2Native.FidoCredIdLen(cred);
        if (idPtr == null || idLen <= 0)
        {
            throw new CryptographicException("FIDO2 token returned an empty credential ID.");
        }

        var pubPtr = Libfido2Native.FidoCredPubkeyPtr(cred);
        var pubLen = (int)Libfido2Native.FidoCredPubkeyLen(cred);
        var credId = new ReadOnlySpan<byte>(idPtr, idLen).ToArray();
        var pubKey = pubPtr != null && pubLen > 0 ? new ReadOnlySpan<byte>(pubPtr, pubLen).ToArray() : [];
        return new Fido2EnrollmentCredential(credId, pubKey, devPath);
    }

    private static byte[] ExecuteAssert(
        nint dev,
        nint assertHandle,
        string devPath,
        string rpId,
        ReadOnlySpan<byte> credentialId,
        ReadOnlySpan<byte> salt32,
        byte[]? pinNull)
    {
        CheckFido(Libfido2Native.FidoDevOpen(dev, devPath), "fido_dev_open");
        try
        {
            ConfigureAssertRequest(assertHandle, rpId, credentialId, salt32);
            fixed (byte* pinPtr = pinNull)
            {
                CheckFido(Libfido2Native.FidoDevGetAssert(dev, assertHandle, pinNull is null ? null : pinPtr), "fido_dev_get_assert");
            }

            return ReadAssertSecret(assertHandle);
        }
        finally
        {
            _ = Libfido2Native.FidoDevClose(dev);
        }
    }

    private static void ConfigureAssertRequest(nint assertHandle, string rpId, ReadOnlySpan<byte> credentialId, ReadOnlySpan<byte> salt32)
    {
        CheckFido(Libfido2Native.FidoAssertSetRp(assertHandle, rpId), "fido_assert_set_rp");
        Span<byte> clientDataHash = stackalloc byte[32];
        SHA256.HashData(salt32, clientDataHash);
        fixed (byte* cdhPtr = clientDataHash)
        {
            CheckFido(Libfido2Native.FidoAssertSetClientdataHash(assertHandle, cdhPtr, 32), "fido_assert_set_clientdata_hash");
        }

        fixed (byte* credPtr = credentialId)
        {
            CheckFido(Libfido2Native.FidoAssertAllowCred(assertHandle, credPtr, (nuint)credentialId.Length), "fido_assert_allow_cred");
        }

        CheckFido(Libfido2Native.FidoAssertSetExtensions(assertHandle, Libfido2Native.FidoExtHmacSecret), "fido_assert_set_extensions(HMAC_SECRET)");
        fixed (byte* saltPtr = salt32)
        {
            CheckFido(Libfido2Native.FidoAssertSetHmacSalt(assertHandle, saltPtr, 32), "fido_assert_set_hmac_salt");
        }
    }

    private static byte[] ReadAssertSecret(nint assertHandle)
    {
        var secretPtr = Libfido2Native.FidoAssertHmacSecretPtr(assertHandle, 0);
        var secretLen = (int)Libfido2Native.FidoAssertHmacSecretLen(assertHandle, 0);
        if (secretPtr == null || secretLen != 32)
        {
            throw new CryptographicException($"FIDO2 authenticator did not return a 32-byte hmac-secret (len={secretLen}).");
        }

        var output = new byte[32];
        new ReadOnlySpan<byte>(secretPtr, 32).CopyTo(output);
        return output;
    }
}
