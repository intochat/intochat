namespace IntoChat.OS.Graph;

public sealed record GraphBCsrSnapshot(byte[] Payload);

public interface IGraphBCsrSerializable
{
    byte[] ExportCsrBinary(string? parentMerkleCommitCid = null);

    void HydrateFromCsrBinary(ReadOnlySpan<byte> raw);
}
