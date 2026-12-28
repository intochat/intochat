namespace IntoChat.Sdk.Identity.Mesh;

public sealed record MlsInviteOutcome(byte[] WelcomeBytes, byte[] CommitBytes, long NewEpoch);

/// <summary>
/// Pure RFC 9420 OpenMLS group service contract shared by <c>mesh</c>, <c>spaces</c>,
/// <c>chat</c>, and <c>calls</c> without peer-software references.
/// </summary>
public interface IMlsGroupService
{
    byte[] CreateKeyPackage(string memberIdentity);

    long EnsureGroup(string ownerIdentity, string groupId);

    MlsInviteOutcome AddMember(string ownerIdentity, string groupId, ReadOnlySpan<byte> memberKeyPackage);

    string JoinFromWelcome(string memberIdentity, ReadOnlySpan<byte> welcomeBytes);

    long ProcessCommit(string memberIdentity, string groupId, ReadOnlySpan<byte> commitBytes);

    byte[] RemoveMember(string ownerIdentity, string groupId, string removedMemberIdentity, out long newEpoch);

    byte[] EncryptMessage(string senderIdentity, string groupId, ReadOnlySpan<byte> plaintext);

    byte[] DecryptMessage(string recipientIdentity, string groupId, ReadOnlySpan<byte> mlsCiphertext);

    byte[] ExportSecret(string memberIdentity, string groupId, string label, int secretLength = 32);

    long GetEpoch(string memberIdentity, string groupId);
}
