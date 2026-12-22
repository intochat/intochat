using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.OS.Modules.Infrastructure.Secrets.Contracts;

namespace IntoChat.OS.Host.Custody.PinVault;

internal static class PinVaultStatusParser
{
    internal static PinVaultStatusSnapshot ParseStatusJson(string json, PinnedSecretReceiverVault? receiverVault)
    {
        if (string.IsNullOrWhiteSpace(json)) { return MergeWithLiveRamState(PinVaultStatusSnapshot.Empty, receiverVault); }
        var parsed = DeserializeWire(json);
        if (parsed is null || parsed.Version is not (1 or 2) || parsed.Entries is null)
        {
            return MergeWithLiveRamState(PinVaultStatusSnapshot.Empty, receiverVault);
        }

        var (entries, inferredLegacy) = CollectEntries(parsed.Entries, receiverVault);
        var vaultExists = parsed.VaultExists ?? (entries.Count > 0 || parsed.EntryCount > 0);
        var entryCount = parsed.EntryCount is { } ec && ec >= entries.Count ? ec : entries.Count;
        var legacyCount = Math.Max(0, parsed.LegacyCount ?? inferredLegacy);
        var snapshot = new PinVaultStatusSnapshot(parsed.Version, [.. entries], vaultExists, entryCount, legacyCount);
        return receiverVault is null ? snapshot : MergeWithLiveRamState(snapshot, receiverVault);
    }

    private static PinVaultStatusJsonWire? DeserializeWire(string json)
    {
        try { return JsonSerializer.Deserialize(json, PinVaultJsonContext.Default.PinVaultStatusJsonWire); }
        catch (JsonException) { return null; }
    }

    private static (List<PinVaultEntryMeta> Entries, int InferredLegacy) CollectEntries(
        PinVaultEntryJsonWire[] rawEntries, PinnedSecretReceiverVault? receiverVault)
    {
        var entries = new List<PinVaultEntryMeta>(rawEntries.Length);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var legacyCount = 0;

        foreach (var item in rawEntries)
        {
            if (item is null || !PinVaultEntryName.IsValid(item.Name) || !seen.Add(item.Name)) { continue; }
            if (IsLegacyFormat(item.Format)) { legacyCount++; }
            entries.Add(MapEntry(item, receiverVault));
        }

        entries.Sort(static (a, b) => string.CompareOrdinal(a.Name, b.Name));
        return (entries, legacyCount);
    }

    private static PinVaultEntryMeta MapEntry(PinVaultEntryJsonWire item, PinnedSecretReceiverVault? receiverVault)
        => new(
            Name: item.Name,
            ReceiverPresent: item.ReceiverPresent,
            UnlockedInRam: receiverVault?.IsUnlockedInRam(item.Name) ?? false,
            Format: NormalizeOptional(item.Format),
            ReceiverCommand: NormalizeOptional(item.ReceiverCommand),
            Kind: NormalizeOptional(item.Kind),
            Description: NormalizeOptional(item.Description),
            Tags: NormalizeTags(item.Tags),
            Expects: NormalizeOptional(item.Expects),
            ReceiverTarget: NormalizeOptional(item.ReceiverTarget));

    internal static bool IsLegacyFormat(string? format)
    {
        if (string.IsNullOrWhiteSpace(format)) { return false; }
        var trimmed = format.Trim();
        return trimmed.StartsWith("pin-vault", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(trimmed, "pin-vault4", StringComparison.OrdinalIgnoreCase);
    }

    private static string? NormalizeOptional(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string[]? NormalizeTags(string[]? tags)
    {
        if (tags is null || tags.Length == 0) { return null; }
        var cleaned = tags.Where(static t => !string.IsNullOrWhiteSpace(t)).Select(static t => t.Trim()).Distinct(StringComparer.Ordinal).ToArray();
        return cleaned.Length > 0 ? cleaned : null;
    }

    internal static PinVaultStatusSnapshot MergeWithLiveRamState(PinVaultStatusSnapshot cliSnapshot, PinnedSecretReceiverVault? receiverVault)
    {
        if (receiverVault is null) { return cliSnapshot; }
        var unlocked = receiverVault.GetUnlockedEntryNames();
        if (cliSnapshot.Entries.Length == 0 && unlocked.Length == 0 && !cliSnapshot.VaultExists) { return PinVaultStatusSnapshot.Empty; }

        var merged = MergeEntries(cliSnapshot.Entries, unlocked, receiverVault);
        var version = cliSnapshot.Version > 0 ? cliSnapshot.Version : 2;
        var entryCount = Math.Max(cliSnapshot.EntryCount, merged.Length);
        return new PinVaultStatusSnapshot(version, merged, cliSnapshot.VaultExists || merged.Length > 0, entryCount, cliSnapshot.LegacyCount);
    }

    private static PinVaultEntryMeta[] MergeEntries(
        PinVaultEntryMeta[] cliEntries, string[] unlocked, PinnedSecretReceiverVault receiverVault)
    {
        var byName = new Dictionary<string, PinVaultEntryMeta>(StringComparer.Ordinal);
        foreach (var entry in cliEntries)
        {
            if (PinVaultEntryName.IsValid(entry.Name))
            {
                byName[entry.Name] = entry with { UnlockedInRam = receiverVault.IsUnlockedInRam(entry.Name) };
            }
        }

        foreach (var ramEntry in unlocked)
        {
            if (!byName.ContainsKey(ramEntry))
            {
                byName[ramEntry] = new PinVaultEntryMeta(ramEntry, ReceiverPresent: null, UnlockedInRam: true);
            }
        }

        var merged = byName.Values.ToArray();
        Array.Sort(merged, static (a, b) => string.CompareOrdinal(a.Name, b.Name));
        return merged;
    }
}

internal sealed record PinVaultStatusJsonWire(
    [property: JsonPropertyName("version")] int Version,
    [property: JsonPropertyName("entries")] PinVaultEntryJsonWire[]? Entries,
    [property: JsonPropertyName("vault_exists")] bool? VaultExists = null,
    [property: JsonPropertyName("entry_count")] int? EntryCount = null,
    [property: JsonPropertyName("legacy_count")] int? LegacyCount = null);

internal sealed record PinVaultEntryJsonWire(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("receiver_present")] bool? ReceiverPresent,
    [property: JsonPropertyName("format")] string? Format = null,
    [property: JsonPropertyName("receiver_command")] string? ReceiverCommand = null,
    [property: JsonPropertyName("kind")] string? Kind = null,
    [property: JsonPropertyName("description")] string? Description = null,
    [property: JsonPropertyName("tags")] string[]? Tags = null,
    [property: JsonPropertyName("expects")] string? Expects = null,
    [property: JsonPropertyName("receiver_target")] string? ReceiverTarget = null);

[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = false)]
[JsonSerializable(typeof(PinVaultStatusJsonWire))]
[JsonSerializable(typeof(PinVaultEntryJsonWire))]
[JsonSerializable(typeof(PinVaultEntryJsonWire[]))]
internal sealed partial class PinVaultJsonContext : JsonSerializerContext;
