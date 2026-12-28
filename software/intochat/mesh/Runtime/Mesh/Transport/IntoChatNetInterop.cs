using System.Runtime.InteropServices;

namespace IntoChat.Software.Mesh.Runtime.Mesh.Transport;

/// <summary>
/// Source-generated Native-AOT .NET 11 P/Invoke bindings to the permissive MIT/Apache-2.0
/// Rust <c>intochat_net</c> library (<c>iroh</c> QUIC + <c>iroh-blobs</c> BLAKE3 + <c>openmls</c> RFC 9420).
/// </summary>
internal static partial class IntoChatNetInterop
{
    private const string LibName = "intochat_net";

    [LibraryImport(LibName, EntryPoint = "ic_net_node_start", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial nint StartNode(string ed25519SeedHex, string relayUrl);

    [LibraryImport(LibName, EntryPoint = "ic_net_node_id")]
    internal static partial int GetNodeId(nint nodeHandle, Span<byte> outBuf, int outCap);

    [LibraryImport(LibName, EntryPoint = "ic_net_node_bound_addr")]
    internal static partial int GetBoundAddr(nint nodeHandle, Span<byte> outBuf, int outCap);

    [LibraryImport(LibName, EntryPoint = "ic_net_send_envelope", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int SendEnvelope(
        nint nodeHandle,
        string targetAddr,
        ReadOnlySpan<byte> payload,
        int payloadLen,
        Span<byte> outResponse,
        int responseCap,
        out int outResponseLen,
        out long outRttUs);

    [LibraryImport(LibName, EntryPoint = "ic_net_recv_envelope")]
    internal static partial int RecvEnvelope(nint nodeHandle, Span<byte> outBuf, int outCap);

    [LibraryImport(LibName, EntryPoint = "ic_net_node_stop")]
    internal static partial void StopNode(nint nodeHandle);

    [LibraryImport(LibName, EntryPoint = "ic_net_blob_put")]
    internal static partial int PutBlob(
        nint nodeHandle,
        ReadOnlySpan<byte> data,
        int dataLen,
        Span<byte> outHashHex,
        int outCap);

    [LibraryImport(LibName, EntryPoint = "ic_net_blob_fetch", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int FetchBlob(
        nint nodeHandle,
        string providerAddr,
        string hashHex,
        Span<byte> outBuf,
        int outCap);

    [LibraryImport(LibName, EntryPoint = "ic_mls_client_create", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial nint CreateMlsClient(string identityUtf8);

    [LibraryImport(LibName, EntryPoint = "ic_mls_client_free")]
    internal static partial void FreeMlsClient(nint clientHandle);

    [LibraryImport(LibName, EntryPoint = "ic_mls_create_key_package")]
    internal static partial int CreateKeyPackage(nint clientHandle, Span<byte> outBuf, int outCap);

    [LibraryImport(LibName, EntryPoint = "ic_mls_group_create", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int CreateMlsGroup(nint clientHandle, string groupIdUtf8);

    [LibraryImport(LibName, EntryPoint = "ic_mls_group_add_member", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int AddMlsMember(
        nint clientHandle,
        string groupIdUtf8,
        ReadOnlySpan<byte> keyPackage,
        int kpLen,
        Span<byte> outWelcome,
        int welcomeCap,
        Span<byte> outCommit,
        int commitCap,
        out int outWelcomeLen,
        out int outCommitLen);

    [LibraryImport(LibName, EntryPoint = "ic_mls_group_join_from_welcome")]
    internal static partial int JoinMlsGroupFromWelcome(
        nint clientHandle,
        ReadOnlySpan<byte> welcome,
        int welcomeLen,
        Span<byte> outGroupId,
        int groupIdCap);

    [LibraryImport(LibName, EntryPoint = "ic_mls_group_encrypt", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int EncryptMlsMessage(
        nint clientHandle,
        string groupIdUtf8,
        ReadOnlySpan<byte> plaintext,
        int ptLen,
        Span<byte> outCiphertext,
        int ctCap);

    [LibraryImport(LibName, EntryPoint = "ic_mls_group_decrypt", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int DecryptMlsMessage(
        nint clientHandle,
        string groupIdUtf8,
        ReadOnlySpan<byte> mlsMsg,
        int msgLen,
        Span<byte> outPlaintext,
        int ptCap);

    [LibraryImport(LibName, EntryPoint = "ic_mls_group_export_secret", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int ExportMlsSecret(
        nint clientHandle,
        string groupIdUtf8,
        string labelUtf8,
        int secretLen,
        Span<byte> outSecret);

    [LibraryImport(LibName, EntryPoint = "ic_mls_group_remove_member", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int RemoveMlsMember(
        nint clientHandle,
        string groupIdUtf8,
        string memberIdentityUtf8,
        Span<byte> outCommit,
        int commitCap);

    [LibraryImport(LibName, EntryPoint = "ic_mls_group_epoch", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial long GetMlsGroupEpoch(nint clientHandle, string groupIdUtf8);
}
