using System.Globalization;
using IntoChat.OS.Modules.Apps.Packages;

namespace IntoChat.OS.Modules.Apps;

internal static class AppSettingsValidatorHelpers
{
    internal static PackageSettingValidationResult ValidateTypedValue(PackageSettingEntry entry, string value)
        => entry.Type switch
        {
            PackageSettingType.Boolean => ValidateBoolean(entry.Key, value),
            PackageSettingType.Integer => ValidateInteger(entry, value),
            PackageSettingType.Enum => ValidateEnum(entry, value),
            PackageSettingType.String => PackageSettingValidationResult.Ok(value),
            PackageSettingType.ConnectionSlot => ValidateConnectionSlot(entry.Key, value),
            _ => PackageSettingValidationResult.Fail($"Unsupported setting type '{entry.Type}' for '{entry.Key}'."),
        };

    internal static PackageSettingValidationResult ValidateSecretReference(PackageSettingEntry entry, string value)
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

    internal static AppSettingRow BuildRow(PackageSettingEntry entry, IReadOnlyDictionary<string, string>? currentValues)
    {
        string? current = null;
        if (currentValues is not null && currentValues.TryGetValue(entry.Key, out var stored)) { current = stored; }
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
            return new AppSettingRow($"schema:{entry.Key}", entry.Label, AppSettingRowKind.Info, display, detail);
        }
        if (entry.Type == PackageSettingType.Boolean)
        {
            var isOn = string.Equals(current, "true", StringComparison.OrdinalIgnoreCase);
            return new AppSettingRow($"schema:{entry.Key}", entry.Label, AppSettingRowKind.Toggle, isOn ? "true" : "false", detail, On: isOn);
        }
        return new AppSettingRow($"schema:{entry.Key}", entry.Label, AppSettingRowKind.Info, string.IsNullOrWhiteSpace(current) ? "Default" : current, detail);
    }

    private static PackageSettingValidationResult ValidateBoolean(string key, string value)
        => bool.TryParse(value, out var parsed)
            ? PackageSettingValidationResult.Ok(parsed ? "true" : "false")
            : PackageSettingValidationResult.Fail($"Setting '{key}' must be a boolean ('true' or 'false').");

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
            foreach (var option in entry.Options)
            {
                if (string.Equals(option, value, StringComparison.Ordinal))
                {
                    return PackageSettingValidationResult.Ok(option);
                }
            }
        }
        return PackageSettingValidationResult.Fail($"Setting '{entry.Key}' value '{value}' is not in the allowed options.");
    }

    private static PackageSettingValidationResult ValidateConnectionSlot(string key, string value)
        => string.IsNullOrWhiteSpace(value) || value.Any(char.IsWhiteSpace)
            ? PackageSettingValidationResult.Fail($"Connection slot setting '{key}' must be a non-empty slot identifier.")
            : PackageSettingValidationResult.Ok(value);
}
