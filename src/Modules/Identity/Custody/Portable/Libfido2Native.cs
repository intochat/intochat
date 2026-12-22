using System.Runtime.InteropServices;

namespace IntoChat.OS.Host.Custody.Portable;

internal static unsafe partial class Libfido2Native
{
    internal const int FidoOk = 0;
    internal const int FidoExtHmacSecret = 0x01;
    internal const int CoseEs256 = -7;
    internal const int MaxDevices = 16;

    [LibraryImport("fido2", EntryPoint = "fido_init")]
    internal static partial void FidoInit(int flags);

    [LibraryImport("fido2", EntryPoint = "fido_strerr")]
    internal static partial nint FidoStrerr(int err);

    [LibraryImport("fido2", EntryPoint = "fido_dev_info_new")]
    internal static partial nint FidoDevInfoNew(nuint n);

    [LibraryImport("fido2", EntryPoint = "fido_dev_info_free")]
    internal static partial void FidoDevInfoFree(ref nint devlist, nuint n);

    [LibraryImport("fido2", EntryPoint = "fido_dev_info_manifest")]
    internal static partial int FidoDevInfoManifest(nint devlist, nuint ilen, out nuint olen);

    [LibraryImport("fido2", EntryPoint = "fido_dev_info_ptr")]
    internal static partial nint FidoDevInfoPtr(nint devlist, nuint i);

    [LibraryImport("fido2", EntryPoint = "fido_dev_info_path")]
    internal static partial nint FidoDevInfoPath(nint di);

    [LibraryImport("fido2", EntryPoint = "fido_dev_new")]
    internal static partial nint FidoDevNew();

    [LibraryImport("fido2", EntryPoint = "fido_dev_free")]
    internal static partial void FidoDevFree(ref nint dev);

    [LibraryImport("fido2", EntryPoint = "fido_dev_open", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int FidoDevOpen(nint dev, string path);

    [LibraryImport("fido2", EntryPoint = "fido_dev_close")]
    internal static partial int FidoDevClose(nint dev);

    [LibraryImport("fido2", EntryPoint = "fido_dev_make_cred")]
    internal static partial int FidoDevMakeCred(nint dev, nint cred, byte* pin);

    [LibraryImport("fido2", EntryPoint = "fido_dev_get_assert")]
    internal static partial int FidoDevGetAssert(nint dev, nint assertHandle, byte* pin);

    [LibraryImport("fido2", EntryPoint = "fido_cred_new")]
    internal static partial nint FidoCredNew();

    [LibraryImport("fido2", EntryPoint = "fido_cred_free")]
    internal static partial void FidoCredFree(ref nint cred);

    [LibraryImport("fido2", EntryPoint = "fido_cred_set_type")]
    internal static partial int FidoCredSetType(nint cred, int cose);

    [LibraryImport("fido2", EntryPoint = "fido_cred_set_clientdata_hash")]
    internal static partial int FidoCredSetClientdataHash(nint cred, byte* ptr, nuint len);

    [LibraryImport("fido2", EntryPoint = "fido_cred_set_rp", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int FidoCredSetRp(nint cred, string id, string name);

    [LibraryImport("fido2", EntryPoint = "fido_cred_set_user", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int FidoCredSetUser(nint cred, byte* userId, nuint userIdLen, string name, string displayName, string? icon);

    [LibraryImport("fido2", EntryPoint = "fido_cred_set_extensions")]
    internal static partial int FidoCredSetExtensions(nint cred, int flags);

    [LibraryImport("fido2", EntryPoint = "fido_cred_id_ptr")]
    internal static partial byte* FidoCredIdPtr(nint cred);

    [LibraryImport("fido2", EntryPoint = "fido_cred_id_len")]
    internal static partial nuint FidoCredIdLen(nint cred);

    [LibraryImport("fido2", EntryPoint = "fido_cred_pubkey_ptr")]
    internal static partial byte* FidoCredPubkeyPtr(nint cred);

    [LibraryImport("fido2", EntryPoint = "fido_cred_pubkey_len")]
    internal static partial nuint FidoCredPubkeyLen(nint cred);

    [LibraryImport("fido2", EntryPoint = "fido_assert_new")]
    internal static partial nint FidoAssertNew();

    [LibraryImport("fido2", EntryPoint = "fido_assert_free")]
    internal static partial void FidoAssertFree(ref nint assertHandle);

    [LibraryImport("fido2", EntryPoint = "fido_assert_set_rp", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int FidoAssertSetRp(nint assertHandle, string id);

    [LibraryImport("fido2", EntryPoint = "fido_assert_set_clientdata_hash")]
    internal static partial int FidoAssertSetClientdataHash(nint assertHandle, byte* ptr, nuint len);

    [LibraryImport("fido2", EntryPoint = "fido_assert_allow_cred")]
    internal static partial int FidoAssertAllowCred(nint assertHandle, byte* ptr, nuint len);

    [LibraryImport("fido2", EntryPoint = "fido_assert_set_extensions")]
    internal static partial int FidoAssertSetExtensions(nint assertHandle, int flags);

    [LibraryImport("fido2", EntryPoint = "fido_assert_set_hmac_salt")]
    internal static partial int FidoAssertSetHmacSalt(nint assertHandle, byte* ptr, nuint len);

    [LibraryImport("fido2", EntryPoint = "fido_assert_hmac_secret_ptr")]
    internal static partial byte* FidoAssertHmacSecretPtr(nint assertHandle, nuint idx);

    [LibraryImport("fido2", EntryPoint = "fido_assert_hmac_secret_len")]
    internal static partial nuint FidoAssertHmacSecretLen(nint assertHandle, nuint idx);
}
