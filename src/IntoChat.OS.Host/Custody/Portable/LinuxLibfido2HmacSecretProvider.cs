using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace IntoChat.OS.Host.Custody.Portable;

/// <summary>
/// Zero-reflection Native AOT Linux CTAP2 FIDO2 <c>hmac-secret</c> hardware authenticator provider
/// backed by <c>libfido2.so.1</c> (<c>fido_dev_info_manifest</c>, <c>fido_cred_set_extensions(FIDO_EXT_HMAC_SECRET)</c>,
/// <c>fido_assert_set_extensions(FIDO_EXT_HMAC_SECRET)</c>, <c>fido_assert_hmac_secret_ptr</c>) over <c>/dev/hidraw*</c>.
/// </summary>
public sealed unsafe partial class LinuxLibfido2HmacSecretProvider : IFido2HmacSecretProvider
{
    private const int FidoOk = 0;
    private const int FidoExtHmacSecret = 0x01;
    private const int CoseEs256 = -7;
    private const int MaxDevices = 16;

    public Fido2EnrollmentCredential EnrollCredential(string rpId, ReadOnlySpan<byte> pin)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rpId);
        EnsureLinuxAndInitialized();

        var devPath = DiscoverFirstFido2DevicePath();
        var dev = FidoDevNew();
        if (dev == nint.Zero)
        {
            throw new CryptographicException("libfido2 failed allocating fido_dev_t.");
        }

        var cred = FidoCredNew();
        if (cred == nint.Zero)
        {
            FidoDevFree(ref dev);
            throw new CryptographicException("libfido2 failed allocating fido_cred_t.");
        }

        byte[]? pinNullTerminated = CreateNullTerminatedSecret(pin);
        try
        {
            CheckFido(FidoDevOpen(dev, devPath), "fido_dev_open");
            try
            {
                CheckFido(FidoCredSetType(cred, CoseEs256), "fido_cred_set_type");
                Span<byte> clientDataHash = stackalloc byte[32];
                RandomNumberGenerator.Fill(clientDataHash);
                fixed (byte* cdhPtr = clientDataHash)
                {
                    CheckFido(FidoCredSetClientdataHash(cred, cdhPtr, 32), "fido_cred_set_clientdata_hash");
                }

                CheckFido(FidoCredSetRp(cred, rpId, "IntoChat Sovereign OS"), "fido_cred_set_rp");

                Span<byte> userId = stackalloc byte[32];
                RandomNumberGenerator.Fill(userId);
                fixed (byte* uidPtr = userId)
                {
                    CheckFido(FidoCredSetUser(cred, uidPtr, 32, "owner", "Sovereign Owner", null), "fido_cred_set_user");
                }

                CheckFido(FidoCredSetExtensions(cred, FidoExtHmacSecret), "fido_cred_set_extensions(HMAC_SECRET)");

                fixed (byte* pinPtr = pinNullTerminated)
                {
                    CheckFido(FidoDevMakeCred(dev, cred, pinNullTerminated is null ? null : pinPtr), "fido_dev_make_cred");
                }

                var idPtr = FidoCredIdPtr(cred);
                var idLen = (int)FidoCredIdLen(cred);
                if (idPtr == null || idLen <= 0)
                {
                    throw new CryptographicException("FIDO2 token returned an empty credential ID.");
                }

                var pubPtr = FidoCredPubkeyPtr(cred);
                var pubLen = (int)FidoCredPubkeyLen(cred);
                var credId = new ReadOnlySpan<byte>(idPtr, idLen).ToArray();
                var pubKey = pubPtr != null && pubLen > 0 ? new ReadOnlySpan<byte>(pubPtr, pubLen).ToArray() : [];
                return new Fido2EnrollmentCredential(credId, pubKey, devPath);
            }
            finally
            {
                _ = FidoDevClose(dev);
            }
        }
        finally
        {
            if (pinNullTerminated is not null)
            {
                CryptographicOperations.ZeroMemory(pinNullTerminated);
            }

            FidoCredFree(ref cred);
            FidoDevFree(ref dev);
        }
    }

    public byte[] GetHmacSecret32(string rpId, ReadOnlySpan<byte> credentialId, ReadOnlySpan<byte> salt32, ReadOnlySpan<byte> pin)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rpId);
        if (credentialId.IsEmpty)
        {
            throw new ArgumentException("FIDO2 credentialId is required.", nameof(credentialId));
        }

        if (salt32.Length != 32)
        {
            throw new ArgumentException("FIDO2 hmac-secret salt must be exactly 32 bytes.", nameof(salt32));
        }

        EnsureLinuxAndInitialized();
        var devPath = DiscoverFirstFido2DevicePath();
        var dev = FidoDevNew();
        if (dev == nint.Zero)
        {
            throw new CryptographicException("libfido2 failed allocating fido_dev_t.");
        }

        var assertHandle = FidoAssertNew();
        if (assertHandle == nint.Zero)
        {
            FidoDevFree(ref dev);
            throw new CryptographicException("libfido2 failed allocating fido_assert_t.");
        }

        byte[]? pinNullTerminated = CreateNullTerminatedSecret(pin);
        try
        {
            CheckFido(FidoDevOpen(dev, devPath), "fido_dev_open");
            try
            {
                CheckFido(FidoAssertSetRp(assertHandle, rpId), "fido_assert_set_rp");

                Span<byte> clientDataHash = stackalloc byte[32];
                SHA256.HashData(salt32, clientDataHash);
                fixed (byte* cdhPtr = clientDataHash)
                {
                    CheckFido(FidoAssertSetClientdataHash(assertHandle, cdhPtr, 32), "fido_assert_set_clientdata_hash");
                }

                fixed (byte* credPtr = credentialId)
                {
                    CheckFido(FidoAssertAllowCred(assertHandle, credPtr, (nuint)credentialId.Length), "fido_assert_allow_cred");
                }

                CheckFido(FidoAssertSetExtensions(assertHandle, FidoExtHmacSecret), "fido_assert_set_extensions(HMAC_SECRET)");
                fixed (byte* saltPtr = salt32)
                {
                    CheckFido(FidoAssertSetHmacSalt(assertHandle, saltPtr, 32), "fido_assert_set_hmac_salt");
                }

                fixed (byte* pinPtr = pinNullTerminated)
                {
                    CheckFido(FidoDevGetAssert(dev, assertHandle, pinNullTerminated is null ? null : pinPtr), "fido_dev_get_assert");
                }

                var secretPtr = FidoAssertHmacSecretPtr(assertHandle, 0);
                var secretLen = (int)FidoAssertHmacSecretLen(assertHandle, 0);
                if (secretPtr == null || secretLen != 32)
                {
                    throw new CryptographicException($"FIDO2 authenticator did not return a 32-byte hmac-secret (len={secretLen}).");
                }

                var output = new byte[32];
                new ReadOnlySpan<byte>(secretPtr, 32).CopyTo(output);
                return output;
            }
            finally
            {
                _ = FidoDevClose(dev);
            }
        }
        finally
        {
            if (pinNullTerminated is not null)
            {
                CryptographicOperations.ZeroMemory(pinNullTerminated);
            }

            FidoAssertFree(ref assertHandle);
            FidoDevFree(ref dev);
        }
    }

    private static string DiscoverFirstFido2DevicePath()
    {
        var devList = FidoDevInfoNew(MaxDevices);
        if (devList == nint.Zero)
        {
            throw new CryptographicException("libfido2 failed allocating fido_dev_info_t list.");
        }

        try
        {
            CheckFido(FidoDevInfoManifest(devList, MaxDevices, out var found), "fido_dev_info_manifest");
            if (found == 0)
            {
                throw new CryptographicException("No USB/HID CTAP2 FIDO2 security key detected on /dev/hidraw*.");
            }

            var entry = FidoDevInfoPtr(devList, 0);
            var pathPtr = FidoDevInfoPath(entry);
            var path = Marshal.PtrToStringUTF8(pathPtr);
            if (string.IsNullOrWhiteSpace(path))
            {
                throw new CryptographicException("Detected FIDO2 authenticator reported an empty device path.");
            }

            return path;
        }
        finally
        {
            FidoDevInfoFree(ref devList, MaxDevices);
        }
    }

    private static void EnsureLinuxAndInitialized()
    {
        if (!OperatingSystem.IsLinux())
        {
            throw new PlatformNotSupportedException("LinuxLibfido2HmacSecretProvider requires Linux /dev/hidraw* and libfido2.so.1.");
        }

        FidoInit(0);
    }

    private static byte[]? CreateNullTerminatedSecret(ReadOnlySpan<byte> pin)
    {
        if (pin.IsEmpty)
        {
            return null;
        }

        var buf = new byte[pin.Length + 1];
        pin.CopyTo(buf);
        buf[pin.Length] = 0;
        return buf;
    }

    private static void CheckFido(int rc, string operation)
    {
        if (rc == FidoOk)
        {
            return;
        }

        var errPtr = FidoStrerr(rc);
        var errText = errPtr != nint.Zero ? Marshal.PtrToStringUTF8(errPtr) : $"rc={rc}";
        throw new CryptographicException($"CTAP2 FIDO2 operation '{operation}' failed: {errText} ({rc}).");
    }

    [LibraryImport("fido2", EntryPoint = "fido_init")]
    private static partial void FidoInit(int flags);

    [LibraryImport("fido2", EntryPoint = "fido_strerr")]
    private static partial nint FidoStrerr(int err);

    [LibraryImport("fido2", EntryPoint = "fido_dev_info_new")]
    private static partial nint FidoDevInfoNew(nuint n);

    [LibraryImport("fido2", EntryPoint = "fido_dev_info_free")]
    private static partial void FidoDevInfoFree(ref nint devlist, nuint n);

    [LibraryImport("fido2", EntryPoint = "fido_dev_info_manifest")]
    private static partial int FidoDevInfoManifest(nint devlist, nuint ilen, out nuint olen);

    [LibraryImport("fido2", EntryPoint = "fido_dev_info_ptr")]
    private static partial nint FidoDevInfoPtr(nint devlist, nuint i);

    [LibraryImport("fido2", EntryPoint = "fido_dev_info_path")]
    private static partial nint FidoDevInfoPath(nint di);

    [LibraryImport("fido2", EntryPoint = "fido_dev_new")]
    private static partial nint FidoDevNew();

    [LibraryImport("fido2", EntryPoint = "fido_dev_free")]
    private static partial void FidoDevFree(ref nint dev);

    [LibraryImport("fido2", EntryPoint = "fido_dev_open", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int FidoDevOpen(nint dev, string path);

    [LibraryImport("fido2", EntryPoint = "fido_dev_close")]
    private static partial int FidoDevClose(nint dev);

    [LibraryImport("fido2", EntryPoint = "fido_dev_make_cred")]
    private static partial int FidoDevMakeCred(nint dev, nint cred, byte* pin);

    [LibraryImport("fido2", EntryPoint = "fido_dev_get_assert")]
    private static partial int FidoDevGetAssert(nint dev, nint assertHandle, byte* pin);

    [LibraryImport("fido2", EntryPoint = "fido_cred_new")]
    private static partial nint FidoCredNew();

    [LibraryImport("fido2", EntryPoint = "fido_cred_free")]
    private static partial void FidoCredFree(ref nint cred);

    [LibraryImport("fido2", EntryPoint = "fido_cred_set_type")]
    private static partial int FidoCredSetType(nint cred, int cose);

    [LibraryImport("fido2", EntryPoint = "fido_cred_set_clientdata_hash")]
    private static partial int FidoCredSetClientdataHash(nint cred, byte* ptr, nuint len);

    [LibraryImport("fido2", EntryPoint = "fido_cred_set_rp", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int FidoCredSetRp(nint cred, string id, string name);

    [LibraryImport("fido2", EntryPoint = "fido_cred_set_user", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int FidoCredSetUser(nint cred, byte* userId, nuint userIdLen, string name, string displayName, string? icon);

    [LibraryImport("fido2", EntryPoint = "fido_cred_set_extensions")]
    private static partial int FidoCredSetExtensions(nint cred, int flags);

    [LibraryImport("fido2", EntryPoint = "fido_cred_id_ptr")]
    private static partial byte* FidoCredIdPtr(nint cred);

    [LibraryImport("fido2", EntryPoint = "fido_cred_id_len")]
    private static partial nuint FidoCredIdLen(nint cred);

    [LibraryImport("fido2", EntryPoint = "fido_cred_pubkey_ptr")]
    private static partial byte* FidoCredPubkeyPtr(nint cred);

    [LibraryImport("fido2", EntryPoint = "fido_cred_pubkey_len")]
    private static partial nuint FidoCredPubkeyLen(nint cred);

    [LibraryImport("fido2", EntryPoint = "fido_assert_new")]
    private static partial nint FidoAssertNew();

    [LibraryImport("fido2", EntryPoint = "fido_assert_free")]
    private static partial void FidoAssertFree(ref nint assertHandle);

    [LibraryImport("fido2", EntryPoint = "fido_assert_set_rp", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int FidoAssertSetRp(nint assertHandle, string id);

    [LibraryImport("fido2", EntryPoint = "fido_assert_set_clientdata_hash")]
    private static partial int FidoAssertSetClientdataHash(nint assertHandle, byte* ptr, nuint len);

    [LibraryImport("fido2", EntryPoint = "fido_assert_allow_cred")]
    private static partial int FidoAssertAllowCred(nint assertHandle, byte* ptr, nuint len);

    [LibraryImport("fido2", EntryPoint = "fido_assert_set_extensions")]
    private static partial int FidoAssertSetExtensions(nint assertHandle, int flags);

    [LibraryImport("fido2", EntryPoint = "fido_assert_set_hmac_salt")]
    private static partial int FidoAssertSetHmacSalt(nint assertHandle, byte* ptr, nuint len);

    [LibraryImport("fido2", EntryPoint = "fido_assert_hmac_secret_ptr")]
    private static partial byte* FidoAssertHmacSecretPtr(nint assertHandle, nuint idx);

    [LibraryImport("fido2", EntryPoint = "fido_assert_hmac_secret_len")]
    private static partial nuint FidoAssertHmacSecretLen(nint assertHandle, nuint idx);
}
