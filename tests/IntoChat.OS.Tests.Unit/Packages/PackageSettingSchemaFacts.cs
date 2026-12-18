using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Packages;
using Xunit;

namespace IntoChat.OS.Tests.Unit.Packages;

public sealed class PackageSettingSchemaFacts
{
    private static PackageSettingSchema SampleSchema() => new(
    [
        new PackageSettingEntry("enabled", PackageSettingType.Boolean, "Enable Sync", "true", Scope: PackageSettingScope.Brain),
        new PackageSettingEntry("syncIntervalMinutes", PackageSettingType.Integer, "Sync Interval", "15", Min: 5, Max: 1440, Scope: PackageSettingScope.Brain),
        new PackageSettingEntry("mode", PackageSettingType.Enum, "Execution Mode", "cpu", Options: ["cpu", "gpu"], Scope: PackageSettingScope.Device),
        new PackageSettingEntry("apiToken", PackageSettingType.SecretRef, "Provider Token", Scope: PackageSettingScope.Secret, Secret: true, VaultScheme: "pinvault://"),
    ]);

    [Theory]
    [InlineData("settings.consent.sandbox")]
    [InlineData("authority.owner")]
    [InlineData("custody.masterKey")]
    [InlineData("capability.network")]
    [InlineData("sandbox.allowNetwork")]
    [InlineData("permission.admin")]
    [InlineData("secret.raw")]
    public void Reserved_authority_or_capability_keys_are_rejected(string forbiddenKey)
    {
        var schema = SampleSchema();
        var result = AppSettingsSchemaValidator.ValidateValue(schema, forbiddenKey, "true");
        Assert.False(result.IsValid);
        Assert.Contains("authority", result.Error!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Secret_setting_rejects_plaintext_and_accepts_pinvault_reference()
    {
        var schema = SampleSchema();

        var plaintext = AppSettingsSchemaValidator.ValidateValue(schema, "apiToken", "sk-ant-live-secret-1234567890");
        Assert.False(plaintext.IsValid);

        var validRef = AppSettingsSchemaValidator.ValidateValue(schema, "apiToken", "pinvault://provider/anthropic");
        Assert.True(validRef.IsValid);
        Assert.Equal("pinvault://provider/anthropic", validRef.NormalizedValue);
    }

    [Fact]
    public void Integer_and_enum_constraints_are_enforced()
    {
        var schema = SampleSchema();

        Assert.False(AppSettingsSchemaValidator.ValidateValue(schema, "syncIntervalMinutes", "2").IsValid);
        Assert.False(AppSettingsSchemaValidator.ValidateValue(schema, "syncIntervalMinutes", "9999").IsValid);
        Assert.True(AppSettingsSchemaValidator.ValidateValue(schema, "syncIntervalMinutes", "30").IsValid);

        Assert.False(AppSettingsSchemaValidator.ValidateValue(schema, "mode", "tpu").IsValid);
        Assert.True(AppSettingsSchemaValidator.ValidateValue(schema, "mode", "gpu").IsValid);
    }

    [Fact]
    public void BuildSettingsSection_projects_schema_declaratively_with_masked_secrets()
    {
        var schema = SampleSchema();
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["enabled"] = "true",
            ["syncIntervalMinutes"] = "60",
            ["mode"] = "gpu",
            ["apiToken"] = "pinvault://provider/anthropic",
        };

        var section = AppSettingsSchemaValidator.BuildSettingsSection("pkg", "Package Settings", schema, values);
        Assert.Equal(4, section.Rows.Length);
        Assert.Equal(AppSettingRowKind.Toggle, section.Rows[0].Kind);
        Assert.True(section.Rows[0].On);
        Assert.Equal("60", section.Rows[1].Value);
        Assert.Contains("Device", section.Rows[2].Detail!, StringComparison.Ordinal);
        Assert.Equal("Configured (vault ref)", section.Rows[3].Value);
        Assert.DoesNotContain("pinvault://provider/anthropic", section.Rows[3].Value!, StringComparison.Ordinal);
    }
}
