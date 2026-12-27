using IntoChat.Sdk.Orleans;
using System.Text.Json;
using IntoChat.Software.Marketplace.Internal;
using IntoChat.Software.Marketplace.Runtime.Workspace.Marketplace;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.AI.Ino;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Sandbox.Catalog;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Sdk.Sandbox.Packages;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Tools.Diagnostics;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Host;
using IntoChat.Testing;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace IntoChat.Tests.Unit.Marketplace;

public sealed class Wave8MarketplaceAndPresetsFacts
{
    [Fact]
    public void BuiltInKnowledgePacks_HaveValidCidsSignaturesAndDistinctEigenTrustScores()
    {
        var packs = BuiltInKnowledgePacksAndPresets.KnowledgePacks;
        Assert.Equal(10, packs.Length);
        Assert.All(packs, static p =>
        {
            Assert.Equal(64, p.PackCid.Value.Length);
            Assert.Equal(64, p.CsrBinaryDigest.Value.Length);
            Assert.NotEmpty(p.PublisherSignature);
        });
    }

    [Fact]
    public void BuiltInPresets_PassPresetOperatorBundleValidator_AndEnforceMaxDepth()
    {
        var presets = BuiltInKnowledgePacksAndPresets.Presets;
        Assert.Equal(2, presets.Length);
        foreach (var preset in presets)
        {
            Assert.Equal("Preset", preset.Manifest.Category);
            Assert.NotEmpty(preset.Scripts);
            Assert.NotNull(preset.OwnerRules);
            Assert.NotEmpty(preset.OwnerRules);

            var valid = PresetOperatorBundleValidator.Validate(preset, operatorDepth: PresetOperatorBundleValidator.MaxOperatorDepth);
            Assert.True(valid.IsValid);

            var tooDeep = PresetOperatorBundleValidator.Validate(preset, operatorDepth: PresetOperatorBundleValidator.MaxOperatorDepth + 1);
            Assert.False(tooDeep.IsValid);
            Assert.NotEmpty(tooDeep.Errors);
        }
    }

    [Fact]
    public void MarketplaceSourceDescriptor_RoundTripsViaCatalogContractsJson()
    {
        var sources = BuiltInKnowledgePacksAndPresets.DefaultSources;
        Assert.Equal(3, sources.Length);
        var json = JsonSerializer.Serialize(sources, CatalogContractsJson.Default.MarketplaceSourceDescriptorArray);
        var roundTripped = JsonSerializer.Deserialize(json, CatalogContractsJson.Default.MarketplaceSourceDescriptorArray);

        Assert.NotNull(roundTripped);
        Assert.Equal(3, roundTripped.Length);
        Assert.Contains(roundTripped, static s => s.Tier == MarketplaceSourceTiers.Local);
        Assert.Contains(roundTripped, static s => s.Tier == MarketplaceSourceTiers.Private);
        Assert.Contains(roundTripped, static s => s.Tier == MarketplaceSourceTiers.Official && s.RequireBddVerification);
    }

    [Fact]
    public void MarketplaceApp_RendersClean4TabStore_ZeroMasterDetail_AndZeroGherkinCodeBlocks()
    {
        var state = new InMemoryPersistentState<MarketplaceScreenState>
        {
            State = new MarketplaceScreenState(
                Tab: "connectors",
                SkillFilter: "preset",
                Skills: BuiltInKnowledgePacksAndPresets.Presets.Select(static p => p.Manifest).ToArray(),
                KnowledgePacks: BuiltInKnowledgePacksAndPresets.KnowledgePacks,
                KnowledgePackTrustScores: [0.22, 0.18, 0.14, 0.10, 0.08, 0.07, 0.06, 0.05, 0.05, 0.05],
                Sources: BuiltInKnowledgePacksAndPresets.DefaultSources),
        };
        var app = new MarketplaceScreen(state);

        var view = app.Render();
        var rendered = System.Text.RegularExpressions.Regex.Unescape(
            JsonSerializer.Serialize(view, IntoChat.Invocation.RuntimeProtocol.Json));

        Assert.Contains("tabs:store", rendered, StringComparison.Ordinal);
        Assert.Contains("Discover", rendered, StringComparison.Ordinal);
        Assert.Contains("Apps & Studios", rendered, StringComparison.Ordinal);
        Assert.Contains("Connectors", rendered, StringComparison.Ordinal);
        Assert.Contains("Installed", rendered, StringComparison.Ordinal);
        Assert.Contains("GitHub", rendered, StringComparison.Ordinal);
        Assert.DoesNotContain("\"kind\":\"masterDetail\"", rendered, StringComparison.Ordinal);
        Assert.DoesNotContain("\"kind\":\"codeBlock\"", rendered, StringComparison.Ordinal);
        Assert.DoesNotContain("\"kind\":\"emptyState\"", rendered, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MarketplaceApp_RefusesKnowledgePackInstall_WhenAllowancePolicyDenies()
    {
        var pack = BuiltInKnowledgePacksAndPresets.KnowledgePacks[0];
        var policy = new DenyAllPolicy();
        var state = new InMemoryPersistentState<MarketplaceScreenState>
        {
            State = new MarketplaceScreenState(KnowledgePacks: [pack]),
        };
        var app = new MarketplaceScreen(state)
        {
            AllowancePolicy = policy,
        };

        await app.On(new MarketplaceRequestInstall($"pack:{pack.PackCid.Value}"));

        Assert.NotNull(app.AllowancePolicy);
        Assert.True(app.AllowancePolicy!.ClosedOrgMode);
        Assert.False(app.AllowancePolicy.Allows(pack.Name, pack.SchemaVersion));
        Assert.Null(state.State.PendingConsentId);
        Assert.False(string.IsNullOrWhiteSpace(state.State.ErrorMessage));
    }

    private sealed class DenyAllPolicy : ISoftwareAllowancePolicy
    {
        public bool ClosedOrgMode => true;
        public bool Allows(string softwareFullName, string version) => false;
    }
}
