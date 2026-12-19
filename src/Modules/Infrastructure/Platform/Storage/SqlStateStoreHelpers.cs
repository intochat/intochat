using System.Globalization;
using DigitalBrain;
using DigitalBrain.State;
using Orleans.Storage;

namespace IntoChat.OS.Host.Storage;

internal sealed record BrainJournalMetadata(
    string FormatKey,
    string ETag,
    IReadOnlyDictionary<string, string> Properties);

internal interface ISyncKeyRingStore
{
    IReadOnlyList<(string Name, byte[] Payload)> ReadKeyRingSync(string scope);

    void WriteKeyRingEntrySync(string scope, string friendlyName, ReadOnlyMemory<byte> payload);
}

internal static class SqlStateStoreHelpers
{
    public static void ValidateOptimisticStamp(string ownerKey, string stateName, BrainRecordStamp current, BrainRecordStamp expected)
    {
        if (string.Equals(expected.ETag, "*", StringComparison.Ordinal)) { return; }
        if (!expected.Exists && expected.ETag is null)
        {
            if (current.Exists)
            {
                throw new InconsistentStateException($"State '{ownerKey}/{stateName}' already exists at ETag '{current.ETag}'.", current.ETag ?? string.Empty, string.Empty);
            }
            return;
        }
        if (!current.Exists || !string.Equals(current.ETag, expected.ETag, StringComparison.Ordinal))
        {
            throw new InconsistentStateException($"ETag mismatch for '{ownerKey}/{stateName}': stored='{current.ETag}', expected='{expected.ETag}'.", current.ETag ?? string.Empty, expected.ETag ?? string.Empty);
        }
    }

    public static (long Version, string ETag) NextStamp(BrainRecordStamp current)
    {
        var nextVersion = current.Exists ? current.Version + 1 : 1;
        return (nextVersion, nextVersion.ToString(CultureInfo.InvariantCulture));
    }

    public static string ComposeJournalKey(string grainType, string grainKey)
        => string.IsNullOrWhiteSpace(grainType) ? grainKey : $"{grainType}/{grainKey}";

    public static string NormalizeBrainId(BrainId brain)
        => string.IsNullOrWhiteSpace(brain.Value) ? "system" : brain.Value;

    public static BrainId InferBrainFromGrainKey(string rawKey)
    {
        if (string.IsNullOrWhiteSpace(rawKey))
        {
            return new BrainId("system");
        }

        var slash = rawKey.IndexOf('/', StringComparison.Ordinal);
        var pipe = rawKey.IndexOf('|', StringComparison.Ordinal);
        var splitAt = slash > 0 && pipe > 0 ? Math.Min(slash, pipe) : Math.Max(slash, pipe);
        if (splitAt > 0)
        {
            var candidate = rawKey[..splitAt].Trim();
            if (IsSafeBrainSegment(candidate))
            {
                return new BrainId(candidate);
            }
        }

        return new BrainId("system");
    }

    public static BrainId InferBrainFromJournalKey(string rawJournalKey)
    {
        var slash = rawJournalKey.IndexOf('/', StringComparison.Ordinal);
        return slash > 0 && slash + 1 < rawJournalKey.Length
            ? InferBrainFromGrainKey(rawJournalKey[(slash + 1)..])
            : InferBrainFromGrainKey(rawJournalKey);
    }

    private static bool IsSafeBrainSegment(string value)
    {
        if (string.IsNullOrEmpty(value) || value.Length > 64)
        {
            return false;
        }

        foreach (var ch in value)
        {
            if (!(char.IsLetterOrDigit(ch) || ch is '-' or '_' or '.'))
            {
                return false;
            }
        }

        return true;
    }
}
