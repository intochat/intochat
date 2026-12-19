using System.Globalization;
using IntoChat.OS.Modules.Apps.Packages;

namespace IntoChat.OS.Modules.Apps;

public readonly record struct PackageSettingValidationResult(
    bool IsValid,
    string? NormalizedValue = null,
    string? Error = null)
{
    public static PackageSettingValidationResult Ok(string normalizedValue) => new(true, normalizedValue);
    public static PackageSettingValidationResult Fail(string error) => new(false, null, error);
}

public static class AppSettingsSchemaValidator
{
    public static PackageSettingValidationResult ValidateEntryDefinition(PackageSettingEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (string.IsNullOrWhiteSpace(entry.Key))
        {
            return PackageSettingValidationResult.Fail("Setting key must be non-empty.");
        }
        if (string.IsNullOrWhiteSpace(entry.Label))
        {
            return PackageSettingValidationResult.Fail($"Setting '{entry.Key}' must specify a label.");
        }
        return ValidateEntrySpecifics(entry);
    }

    private static PackageSettingValidationResult ValidateEntrySpecifics(PackageSettingEntry entry)
    {
        var requiresSecret = entry.Secret || entry.Scope == PackageSettingScope.Secret || entry.Type == PackageSettingType.SecretRef;
        if (requiresSecret && !string.IsNullOrWhiteSpace(entry.DefaultValue))
        {
            return PackageSettingValidationResult.Fail($"Secret setting '{entry.Key}' must not define a plaintext default value.");
        }
        if (entry.Type == PackageSettingType.Enum && (entry.Options is null || entry.Options.Length == 0))
        {
            return PackageSettingValidationResult.Fail($"Enum setting '{entry.Key}' must declare non-empty options.");
        }
        if (entry.Type == PackageSettingType.Integer && entry.Min.HasValue && entry.Max.HasValue && entry.Min.Value > entry.Max.Value)
        {
            return PackageSettingValidationResult.Fail($"Integer setting '{entry.Key}' has min > max.");
        }
        return PackageSettingValidationResult.Ok(string.Empty);
    }

    public static PackageSettingValidationResult ValidateValue(PackageSettingSchema schema, string key, string? rawValue)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        var entry = schema.Entries.FirstOrDefault(e => string.Equals(e.Key, key, StringComparison.Ordinal));
        if (entry is null)
        {
            return PackageSettingValidationResult.Fail($"Setting '{key}' is not declared in PackageSettingSchema.");
        }
        var defCheck = ValidateEntryDefinition(entry);
        if (!defCheck.IsValid) { return defCheck; }

        var value = rawValue ?? entry.DefaultValue ?? string.Empty;
        if (entry.Secret || entry.Scope == PackageSettingScope.Secret || entry.Type == PackageSettingType.SecretRef)
        {
            return AppSettingsValidatorHelpers.ValidateSecretReference(entry, value);
        }
        return AppSettingsValidatorHelpers.ValidateTypedValue(entry, value);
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
            if (!result.IsValid) { return result; }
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
        foreach (var entry in schema.Entries)
        {
            if (!ValidateEntryDefinition(entry).IsValid) { continue; }
            rows.Add(AppSettingsValidatorHelpers.BuildRow(entry, currentValues));
        }
        return new AppSettingsSection(sectionId, title, [.. rows], Searchable: rows.Count > 6, Description: description);
    }
}
