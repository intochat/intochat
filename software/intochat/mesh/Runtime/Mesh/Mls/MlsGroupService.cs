using System.Collections.Concurrent;
using System.Text;
using IntoChat.Sdk.Identity.Mesh;
using IntoChat.Software.Mesh.Runtime.Mesh.Transport;
using IntoChat.Telemetry;

namespace IntoChat.Software.Mesh.Runtime.Mesh.Mls;

/// <summary>
/// Thread-safe managed wrapper over native RFC 9420 <c>OpenMLS</c> (<c>intochat_net</c>)
/// powering personal multi-device sync, E2EE DMs/Spaces, Room-Safe AI leaf consent, and
/// Stage 12 LiveKit <c>SFrame</c> media key derivation.
/// </summary>
internal sealed class MlsGroupService : IMlsGroupService, IDisposable
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, nint> _clients = new(StringComparer.OrdinalIgnoreCase);
    private bool _disposed;

    public byte[] CreateKeyPackage(string memberIdentity)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(memberIdentity);
        lock (_gate)
        {
            var handle = GetOrCreateClientLocked(memberIdentity);
            var buf = new byte[8192];
            var len = IntoChatNetInterop.CreateKeyPackage(handle, buf, buf.Length);
            if (len <= 0)
            {
                throw new InvalidOperationException($"ic_mls_create_key_package failed ({len}) for '{memberIdentity}'.");
            }

            return buf[..len];
        }
    }

    public long EnsureGroup(string ownerIdentity, string groupId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerIdentity);
        ArgumentException.ThrowIfNullOrWhiteSpace(groupId);
        lock (_gate)
        {
            var handle = GetOrCreateClientLocked(ownerIdentity);
            var existingEpoch = IntoChatNetInterop.GetMlsGroupEpoch(handle, groupId);
            if (existingEpoch >= 0)
            {
                return existingEpoch;
            }

            var rc = IntoChatNetInterop.CreateMlsGroup(handle, groupId);
            if (rc != 0)
            {
                throw new InvalidOperationException($"ic_mls_group_create failed ({rc}) for '{groupId}'.");
            }

            return IntoChatNetInterop.GetMlsGroupEpoch(handle, groupId);
        }
    }

    public MlsInviteOutcome AddMember(string ownerIdentity, string groupId, ReadOnlySpan<byte> memberKeyPackage)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerIdentity);
        ArgumentException.ThrowIfNullOrWhiteSpace(groupId);
        lock (_gate)
        {
            var handle = GetOrCreateClientLocked(ownerIdentity);
            var welcome = new byte[16384];
            var commit = new byte[16384];
            var rc = IntoChatNetInterop.AddMlsMember(
                handle,
                groupId,
                memberKeyPackage,
                memberKeyPackage.Length,
                welcome,
                welcome.Length,
                commit,
                commit.Length,
                out var welcomeLen,
                out var commitLen);
            if (rc != 0)
            {
                throw new InvalidOperationException($"ic_mls_group_add_member failed ({rc}) for '{groupId}'.");
            }

            var epoch = IntoChatNetInterop.GetMlsGroupEpoch(handle, groupId);
            IntoChatTelemetry.MlsEpochCommits.Add(1, new KeyValuePair<string, object?>("op", "add"));
            return new MlsInviteOutcome(welcome[..welcomeLen], commit[..commitLen], epoch);
        }
    }

    public string JoinFromWelcome(string memberIdentity, ReadOnlySpan<byte> welcomeBytes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(memberIdentity);
        lock (_gate)
        {
            var handle = GetOrCreateClientLocked(memberIdentity);
            var gidBuf = new byte[256];
            var len = IntoChatNetInterop.JoinMlsGroupFromWelcome(handle, welcomeBytes, welcomeBytes.Length, gidBuf, gidBuf.Length);
            if (len <= 0)
            {
                throw new InvalidOperationException($"ic_mls_group_join_from_welcome failed ({len}) for '{memberIdentity}'.");
            }

            return Encoding.UTF8.GetString(gidBuf, 0, len);
        }
    }

    public long ProcessCommit(string memberIdentity, string groupId, ReadOnlySpan<byte> commitBytes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(memberIdentity);
        ArgumentException.ThrowIfNullOrWhiteSpace(groupId);
        lock (_gate)
        {
            var handle = GetOrCreateClientLocked(memberIdentity);
            var dummy = new byte[256];
            var rc = IntoChatNetInterop.DecryptMlsMessage(handle, groupId, commitBytes, commitBytes.Length, dummy, dummy.Length);
            if (rc < 0)
            {
                throw new InvalidOperationException($"ic_mls_group_decrypt (commit) failed ({rc}) for '{memberIdentity}' in '{groupId}'.");
            }

            IntoChatTelemetry.MlsEpochCommits.Add(1, new KeyValuePair<string, object?>("op", "process_commit"));
            return IntoChatNetInterop.GetMlsGroupEpoch(handle, groupId);
        }
    }

    public byte[] RemoveMember(string ownerIdentity, string groupId, string removedMemberIdentity, out long newEpoch)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerIdentity);
        ArgumentException.ThrowIfNullOrWhiteSpace(groupId);
        ArgumentException.ThrowIfNullOrWhiteSpace(removedMemberIdentity);
        lock (_gate)
        {
            var handle = GetOrCreateClientLocked(ownerIdentity);
            var commit = new byte[16384];
            var len = IntoChatNetInterop.RemoveMlsMember(handle, groupId, removedMemberIdentity, commit, commit.Length);
            if (len <= 0)
            {
                throw new InvalidOperationException($"ic_mls_group_remove_member failed ({len}) removing '{removedMemberIdentity}' from '{groupId}'.");
            }

            newEpoch = IntoChatNetInterop.GetMlsGroupEpoch(handle, groupId);
            IntoChatTelemetry.MlsEpochCommits.Add(1, new KeyValuePair<string, object?>("op", "remove"));
            return commit[..len];
        }
    }

    public byte[] EncryptMessage(string senderIdentity, string groupId, ReadOnlySpan<byte> plaintext)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(senderIdentity);
        ArgumentException.ThrowIfNullOrWhiteSpace(groupId);
        lock (_gate)
        {
            var handle = GetOrCreateClientLocked(senderIdentity);
            var ctBuf = new byte[Math.Max(4096, plaintext.Length + 2048)];
            var len = IntoChatNetInterop.EncryptMlsMessage(handle, groupId, plaintext, plaintext.Length, ctBuf, ctBuf.Length);
            if (len <= 0)
            {
                throw new InvalidOperationException($"ic_mls_group_encrypt failed ({len}) for '{senderIdentity}' in '{groupId}'.");
            }

            return ctBuf[..len];
        }
    }

    public byte[] DecryptMessage(string recipientIdentity, string groupId, ReadOnlySpan<byte> mlsCiphertext)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(recipientIdentity);
        ArgumentException.ThrowIfNullOrWhiteSpace(groupId);
        lock (_gate)
        {
            var handle = GetOrCreateClientLocked(recipientIdentity);
            var ptBuf = new byte[Math.Max(4096, mlsCiphertext.Length + 1024)];
            var len = IntoChatNetInterop.DecryptMlsMessage(handle, groupId, mlsCiphertext, mlsCiphertext.Length, ptBuf, ptBuf.Length);
            if (len < 0)
            {
                throw new InvalidOperationException($"ic_mls_group_decrypt failed ({len}) for '{recipientIdentity}' in '{groupId}'.");
            }

            return ptBuf[..len];
        }
    }

    public byte[] ExportSecret(string memberIdentity, string groupId, string label, int secretLength = 32)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(memberIdentity);
        ArgumentException.ThrowIfNullOrWhiteSpace(groupId);
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        lock (_gate)
        {
            var handle = GetOrCreateClientLocked(memberIdentity);
            var outBuf = new byte[secretLength];
            var len = IntoChatNetInterop.ExportMlsSecret(handle, groupId, label, secretLength, outBuf);
            if (len != secretLength)
            {
                throw new InvalidOperationException($"ic_mls_group_export_secret failed ({len}) for '{groupId}'.");
            }

            return outBuf;
        }
    }

    public long GetEpoch(string memberIdentity, string groupId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(memberIdentity);
        ArgumentException.ThrowIfNullOrWhiteSpace(groupId);
        lock (_gate)
        {
            var handle = GetOrCreateClientLocked(memberIdentity);
            return IntoChatNetInterop.GetMlsGroupEpoch(handle, groupId);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            foreach (var handle in _clients.Values)
            {
                if (handle != nint.Zero)
                {
                    IntoChatNetInterop.FreeMlsClient(handle);
                }
            }

            _clients.Clear();
        }
    }

    private nint GetOrCreateClientLocked(string identity)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_clients.TryGetValue(identity, out var existing) && existing != nint.Zero)
        {
            return existing;
        }

        var created = IntoChatNetInterop.CreateMlsClient(identity);
        if (created == nint.Zero)
        {
            throw new InvalidOperationException($"ic_mls_client_create failed for '{identity}'.");
        }

        _clients[identity] = created;
        return created;
    }
}
