using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Configuration;

namespace IntoChat.Software.Mesh.Runtime.Mesh.Mls;

internal sealed record ZeroKnowledgeMailboxEntry(
    long Sequence,
    string GroupId,
    string StreamKey,
    string SenderIdentity,
    byte[] MlsCiphertext,
    DateTimeOffset StoredUtc);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(ZeroKnowledgeMailboxEntry))]
internal sealed partial class ZeroKnowledgeMailboxJsonContext : JsonSerializerContext;

/// <summary>
/// Zero-knowledge store-and-forward offline ciphertext mailbox: persists ONLY opaque OpenMLS
/// <c>PrivateMessage</c> ciphertexts (zero plaintext, zero keys) so offline devices catch up
/// cleanly on reconnect.
/// </summary>
internal sealed class ZeroKnowledgeMailboxClient(
    IConfiguration? configuration = null,
    TimeProvider? clock = null)
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly Lock _gate = new();
    private readonly ConcurrentDictionary<string, List<ZeroKnowledgeMailboxEntry>> _cache = new(StringComparer.OrdinalIgnoreCase);

    public ZeroKnowledgeMailboxEntry AppendCiphertext(
        string groupId,
        string streamKey,
        string senderIdentity,
        byte[] mlsCiphertext)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(groupId);
        ArgumentException.ThrowIfNullOrWhiteSpace(streamKey);
        ArgumentNullException.ThrowIfNull(mlsCiphertext);

        lock (_gate)
        {
            var list = LoadGroupLocked(groupId);
            var nextSeq = list.Count == 0 ? 1L : list[^1].Sequence + 1L;
            var entry = new ZeroKnowledgeMailboxEntry(
                nextSeq,
                groupId,
                streamKey,
                senderIdentity,
                (byte[])mlsCiphertext.Clone(),
                _clock.GetUtcNow());
            list.Add(entry);
            PersistEntryLocked(groupId, entry);
            return entry;
        }
    }

    public ZeroKnowledgeMailboxEntry[] PullAfter(string groupId, long afterSequence, int maxCount = 128)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(groupId);
        lock (_gate)
        {
            var list = LoadGroupLocked(groupId);
            return list
                .Where(e => e.Sequence > afterSequence)
                .Take(Math.Max(1, maxCount))
                .ToArray();
        }
    }

    private List<ZeroKnowledgeMailboxEntry> LoadGroupLocked(string groupId)
    {
        if (_cache.TryGetValue(groupId, out var cached))
        {
            return cached;
        }

        var list = new List<ZeroKnowledgeMailboxEntry>();
        var file = ResolveMailboxFile(groupId);
        if (file is not null && File.Exists(file))
        {
            foreach (var line in File.ReadLines(file))
            {
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                if (JsonSerializer.Deserialize(line, ZeroKnowledgeMailboxJsonContext.Default.ZeroKnowledgeMailboxEntry) is { } entry)
                {
                    list.Add(entry);
                }
            }
        }

        _cache[groupId] = list;
        return list;
    }

    private void PersistEntryLocked(string groupId, ZeroKnowledgeMailboxEntry entry)
    {
        var file = ResolveMailboxFile(groupId);
        if (file is null)
        {
            return;
        }

        var dir = Path.GetDirectoryName(file);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var json = JsonSerializer.Serialize(entry, ZeroKnowledgeMailboxJsonContext.Default.ZeroKnowledgeMailboxEntry);
        File.AppendAllText(file, json + "\n", Encoding.UTF8);
    }

    private string? ResolveMailboxFile(string groupId)
    {
        if (configuration is null)
        {
            return null;
        }

        var home = configuration["IntoChatOS:Home"]
            ?? Environment.GetEnvironmentVariable("INTOCHAT_HOME")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".intochat");
        var safe = new StringBuilder(groupId.Length);
        foreach (var ch in groupId)
        {
            safe.Append(char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_' ? ch : '_');
        }

        return Path.Combine(Path.GetFullPath(home.Trim()), "state", "mls-mailbox", $"{safe}.jsonl");
    }
}
