using System.Text.Json;
using IntoChat.OS.Modules.Apps.Packages;
using IntoChat.OS.Modules.Apps.Tools;
using Xunit;

namespace IntoChat.OS.Tests.Unit.Packages;

public sealed class PackageManifestAndAotFacts
{
    [Fact]
    public void PackageJsonContext_registers_all_package_and_tool_contract_types()
    {
        Type[] requiredTypes =
        [
            typeof(PackageKind),
            typeof(PackageSettingType),
            typeof(PackageSettingScope),
            typeof(PackageManifest),
            typeof(PackagePublisher),
            typeof(PackageCompatibility),
            typeof(PackageRequirements),
            typeof(PackageConnectionRequirement),
            typeof(PackageSandboxRequirement),
            typeof(PackageContents),
            typeof(PackageSettingSchema),
            typeof(PackageSettingEntry),
            typeof(PackageCatalogEntry),
            typeof(PackageCatalogPage),
            typeof(PackageVersionIndex),
            typeof(KnowledgeBundleManifest),
            typeof(KnowledgeBundleChunk),
            typeof(KnowledgeBundleChunk[]),
            typeof(KnowledgeBundleInstallResult),
            typeof(KnowledgeBundleUninstallResult),
            typeof(AppToolMetadata),
            typeof(AppToolInvocationRequest),
            typeof(AppToolInvocationResult),
        ];

        foreach (var type in requiredTypes)
        {
            Assert.NotNull(PackageJsonContext.Default.GetTypeInfo(type));
        }
    }

    [Theory]
    [InlineData(PackageKind.SkillSet, "skill-set")]
    [InlineData(PackageKind.KnowledgeBundle, "knowledge-bundle")]
    [InlineData(PackageKind.AgentApp, "agent-app")]
    [InlineData(PackageKind.SandboxTool, "sandbox-tool")]
    [InlineData(PackageKind.Composite, "composite")]
    public void PackageManifest_round_trips_all_package_kinds_via_aot_context(PackageKind kind, string expectedWireKind)
    {
        var manifest = new PackageManifest(
            SchemaVersion: PackageManifest.CurrentSchemaVersion,
            Id: "acme.sample-pkg",
            Kind: kind,
            Version: "1.2.0",
            Publisher: new PackagePublisher("acme", "pub", "sig"),
            Compatibility: new PackageCompatibility("0.6.0", ["WinX64", "LinuxX64"], ["Local", "Sovereign"]),
            Requirements: new PackageRequirements(
                SemanticTypes: ["ai.chat"],
                Connections: [new PackageConnectionRequirement("tracker", "linear")],
                Sandbox: new PackageSandboxRequirement(AllowCSharpUnit: kind == PackageKind.SandboxTool, MaxMemoryMb: 128, Network: "none")),
            Contents: new PackageContents(SkillArchive: "skills/domain.intochatskill"),
            SettingsSchema: new PackageSettingSchema(
            [
                new PackageSettingEntry("syncIntervalMinutes", PackageSettingType.Integer, "Sync Interval", "15", Min: 5, Max: 1440, Scope: PackageSettingScope.Brain),
                new PackageSettingEntry("apiToken", PackageSettingType.SecretRef, "Provider Token", Scope: PackageSettingScope.Secret, Secret: true, VaultScheme: "pinvault://"),
            ]));

        var json = JsonSerializer.Serialize(manifest, PackageJsonContext.Default.PackageManifest);
        Assert.Contains($"\"kind\":\"{expectedWireKind}\"", json, StringComparison.Ordinal);

        var roundTripped = JsonSerializer.Deserialize(json, PackageJsonContext.Default.PackageManifest);
        Assert.NotNull(roundTripped);
        Assert.Equal(manifest.Id, roundTripped!.Id);
        Assert.Equal(kind, roundTripped.Kind);
        Assert.Equal(2, roundTripped.SettingsSchema!.Entries.Length);
    }
}
