using System.Globalization;
using IntoChat.OS.Modules.Apps.Packages;

namespace IntoChat.OS.Modules.Apps;

/// <summary>Result of validating a package setting write against <see cref="PackageSettingSchema"/>.</summary>
public readonly record struct PackageSettingValidationResult(
    bool IsValid,
    string? NormalizedValue = null,
    string? Error = null)
{
    public static PackageSettingValidationResult Ok(string normalizedValue) => new(true, normalizedValue);
    public static PackageSettingValidationResult Fail(string error) => new(false, null, error);
}

/// <summary>
/// Validates package setting keys and values against <see cref="PackageSettingSchema"/> and projects
/// declarative schema entries into <see cref="AppSettingsSection"/> rows for <c>AppsSection</c>.
/// </summary>
public static class AppSettingsSchemaValidator
{
    public const int MaxKeyLength = 255;

    private static readonly string[] ReservedAuthorityPrefixes =
    [
        "settings.consent.",
        "authority.",
        "custody.",
        "capability.",
        "sandbox.",
        "permission.",
        "secret.",
    ];

    public static bool IsReservedAuthorityKey(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return true;
        }

        for (var i = 0; i < ReservedAuthorityPrefixes.Length; i++)
        {
            if (key.StartsWith(ReservedAuthorityPrefixes[i], StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public static PackageSettingValidationResult ValidateEntryDefinition(PackageSettingEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        if (string.IsNullOrWhiteSpace(entry.Key) || entry.Key.Length > MaxKeyLength || entry.Key.Contains('=', StringComparison.Ordinal))
        {
            return PackageSettingValidationResult.Fail($"Setting key '{entry.Key}' must be 1..{MaxKeyLength} characters and cannot contain '='.");
        }

        if (IsReservedAuthorityKey(entry.Key))
        {
            return PackageSettingValidationResult.Fail($"Setting key '{entry.Key}' uses a reserved authority or custody prefix and is forbidden.");
        }

        if (entry.Scope == PackageSettingScope.Secret && !entry.Secret && entry.Type != PackageSettingType.SecretRef)
        {
            return PackageSettingValidationResult.Fail($"Setting '{entry.Key}' with scope 'secret' must be marked secret or use type 'secretRef'.");
        }

        if (entry.Type == PackageSettingType.Enum && (entry.Options is null || entry.Options.Length == 0))
        {
            return PackageSettingValidationResult.Fail($"Enum setting '{entry.Key}' must declare at least one option.");
        }

        if (entry.Min.HasValue && entry.Max.HasValue && entry.Min.Value > entry.Max.Value)
        {
            return PackageSettingValidationResult.Fail($"Setting '{entry.Key}' has min ({entry.Min}) greater than max ({entry.Max}).");
        }

        return PackageSettingValidationResult.Ok(entry.Key);
    }

    public static PackageSettingValidationResult ValidateValue(
        PackageSettingSchema schema,
        string key,
        string? rawValue)
    {
        ArgumentNullException.ThrowIfNull(schema);

        if (IsReservedAuthorityKey(key))
        {
            return PackageSettingValidationResult.Fail($"Setting key '{key}' cannot elevate permissions or mutate authority state.");
        }

        PackageSettingEntry? entry = null;
        for (var i = 0; i < schema.Entries.Length; i++)
        {
            if (string.Equals(schema.Entries[i].Key, key, StringComparison.Ordinal))
            {
                entry = schema.Entries[i];
                break;
            }
        }

        if (entry is null)
        {
            return PackageSettingValidationResult.Fail($"Setting '{key}' is not declared in PackageSettingSchema.");
        }

        var defCheck = ValidateEntryDefinition(entry);
        if (!defCheck.IsValid)
        {
            return defCheck;
        }

        var value = rawValue ?? entry.DefaultValue ?? "";
        var isSecret = entry.Secret || entry.Scope == PackageSettingScope.Secret || entry.Type == PackageSettingType.SecretRef;
        if (isSecret)
        {
            return ValidateSecretReference(entry, value);
        }

        return entry.Type switch
        {
            PackageSettingType.Boolean => ValidateBoolean(entry.Key, value),
            PackageSettingType.Integer => ValidateInteger(entry, value),
            PackageSettingType.Enum => ValidateEnum(entry, value),
            PackageSettingType.String => PackageSettingValidationResult.Ok(value),
            PackageSettingType.ConnectionSlot => ValidateConnectionSlot(entry.Key, value),
            _ => PackageSettingValidationResult.Fail($"Unsupported setting type '{entry.Type}' for '{entry.Key}'."),
        };
    }

    public static PackageSettingValidationResult ValidateAll(
        PackageSettingSchema schema,
        IReadOnlyDictionary<string, string> entries)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(entries);

        foreach (var (key, value) in entries)
        {
            var result = ValidateValue(schema, key, value);
            if (!result.IsValid)
            {
                return result;
            }
        }

        return PackageSettingValidationResult.Ok("ok");
    }

    public static AppSettingsSection BuildSettingsSection(
        string sectionId,
        string title,
        PackageSettingSchema schema,
        IReadOnlyDictionary<string, string>? currentValues = null,
        string? description = null)
    {
        ArgumentNullException.ThrowIfNull(schema);

        var rows = new List<AppSettingRow>(schema.Entries.Length);
        for (var i = 0; i < schema.Entries.Length; i++)
        {
            var entry = schema.Entries[i];
            if (!ValidateEntryDefinition(entry).IsValid)
            {
                continue;
            }

            string? current = null;
            if (currentValues is not null && currentValues.TryGetValue(entry.Key, out var stored))
            {
                current = stored;
            }

            current ??= entry.DefaultValue;
            var scopeTag = entry.Scope switch
            {
                PackageSettingScope.Device => "Device",
                PackageSettingScope.Secret => "Vault",
                _ => "Brain",
            };
            var detail = string.IsNullOrWhiteSpace(entry.Description)
                ? $"Scope: {scopeTag}"
                : $"{entry.Description} · Scope: {scopeTag}";

            var isSecret = entry.Secret || entry.Scope == PackageSettingScope.Secret || entry.Type == PackageSettingType.SecretRef;
            if (isSecret)
            {
                var display = string.IsNullOrWhiteSpace(current) ? "Not configured" : "Configured (vault ref)";
                rows.Add(new AppSettingRow(
                    Id: $"schema:{entry.Key}",
                    Label: entry.Label,
                    Kind: AppSettingRowKind.Info,
                    Value: display,
                    Detail: detail));
                continue;
            }

            if (entry.Type == PackageSettingType.Boolean)
            {
                var isOn = string.Equals(current, "true", StringComparison.OrdinalIgnoreCase);
                rows.Add(new AppSettingRow(
                    Id: $"schema:{entry.Key}",
                    Label: entry.Label,
                    Kind: AppSettingRowKind.Toggle,
                    Value: isOn ? "true" : "false",
                    Detail: detail,
                    On: isOn));
                continue;
            }

            rows.Add(new AppSettingRow(
                Id: $"schema:{entry.Key}",
                Label: entry.Label,
                Kind: AppSettingRowKind.Info,
                Value: string.IsNullOrWhiteSpace(current) ? "Default" : current,
                Detail: detail));
        }

        return new AppSettingsSection(
            Id: sectionId,
            Title: title,
            Rows: [.. rows],
            Searchable: rows.Count > 6,
            Description: description);
    }

    private static PackageSettingValidationResult ValidateSecretReference(PackageSettingEntry entry, string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return PackageSettingValidationResult.Fail($"Secret setting '{entry.Key}' must reference a sealed vault entry (e.g. pinvault://...).");
        }

        var requiredScheme = string.IsNullOrWhiteSpace(entry.VaultScheme) ? "pinvault://" : entry.VaultScheme;
        var hasValidScheme = value.StartsWith(requiredScheme, StringComparison.OrdinalIgnoreCase)
            || value.StartsWith("pinvault://", StringComparison.OrdinalIgnoreCase)
            || value.StartsWith("vault://", StringComparison.OrdinalIgnoreCase);

        if (!hasValidScheme)
        {
            return PackageSettingValidationResult.Fail(
                $"Secret setting '{entry.Key}' must store only an opaque vault reference ({requiredScheme}), never plaintext secrets.");
        }

        if (value.Length <= requiredScheme.Length || value.Any(char.IsWhiteSpace))
        {
            return PackageSettingValidationResult.Fail($"Secret setting '{entry.Key}' has a malformed vault reference.");
        }

        return PackageSettingValidationResult.Ok(value);
    }

    private static PackageSettingValidationResult ValidateBoolean(string key, string value)
    {
        if (bool.TryParse(value, out var parsed))
        {
            return PackageSettingValidationResult.Ok(parsed ? "true" : "false");
        }

        return PackageSettingValidationResult.Fail($"Setting '{key}' must be a boolean ('true' or 'false').");
    }

    private static PackageSettingValidationResult ValidateInteger(PackageSettingEntry entry, string value)
    {
        if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
        {
            return PackageSettingValidationResult.Fail($"Setting '{entry.Key}' must be an integer.");
        }

        if (entry.Min.HasValue && parsed < entry.Min.Value)
        {
            return PackageSettingValidationResult.Fail($"Setting '{entry.Key}' must be >= {entry.Min.Value}.");
        }

        if (entry.Max.HasValue && parsed > entry.Max.Value)
        {
            return PackageSettingValidationResult.Fail($"Setting '{entry.Key}' must be <= {entry.Max.Value}.");
        }

        return PackageSettingValidationResult.Ok(parsed.ToString(CultureInfo.InvariantCulture));
    }

    private static PackageSettingValidationResult ValidateEnum(PackageSettingEntry entry, string value)
    {
        if (entry.Options is not null)
        {
            for (var i = 0; i < entry.Options.Length; i++)
            {
                if (string.Equals(entry.Options[i], value, StringComparison.Ordinal))
                {
                    return PackageSettingValidationResult.Ok(entry.Options[i]);
                }
            }
        }

        return PackageSettingValidationResult.Fail($"Setting '{entry.Key}' value '{value}' is not in the allowed options.");
    }

    private static PackageSettingValidationResult ValidateConnectionSlot(string key, string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Any(char.IsWhiteSpace))
        {
            return PackageSettingValidationResult.Fail($"Connection slot setting '{key}' must be a non-empty slot identifier.");
        }

        return PackageSettingValidationResult.Ok(value);
    }
}
