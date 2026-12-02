using IntoChat.OS.Kernel.Install;

namespace IntoChat.OS.Architecture.Tests.Unit;

// Wave B guard rails:
// 1. Declarative Pulumi IaC templates live under deploy/ and POSIX az retry/handover logic lives in scripts/az-retry.sh
//    (LF endings, embedded into IntoChat.OS.Kernel with zero inline bash StringBuilder duplication).
// 2. Opt-in cross-repo ProjectReference unification (eng/IntoChat.OS.Projects.props + ProjectReferences.targets + Unified.proj)
//    maps every packable IntoChat.OS.* and DigitalBrain.* library/module/component project while preserving NuGet defaults.
public sealed class DeclarativeIacAndUnificationFacts
{
    [Fact]
    public void DeclarativePulumiTemplatesAndAzRetryScriptExistWithLfAndMatchEmbeddedAssets()
    {
        var files = new (string RelativePath, string EmbeddedContent)[]
        {
            ("deploy/templates/stack.yaml", PulumiAssets.PulumiYamlTemplate),
            ("deploy/templates/stack-config.yaml", PulumiAssets.StackConfigYamlTemplate),
            ("deploy/command-stop.yaml", PulumiAssets.CommandStopYamlTemplate),
            ("deploy/command-start.yaml", PulumiAssets.CommandStartYamlTemplate),
            ("deploy/policies/deny-aca-session-pools.json", PulumiAssets.PolicyDenyAcaSessionPoolsJson),
            ("deploy/policies/deny-aca-dedicated-and-runaway-scale.json", PulumiAssets.PolicyDenyAcaDedicatedAndScaleJson),
            ("deploy/policies/deny-expensive-compute-and-db-skus.json", PulumiAssets.PolicyDenyExpensiveComputeAndDbSkusJson),
            ("deploy/runbooks/Stop-IntoChatCostBreaker.ps1", PulumiAssets.CostBreakerRunbookScript),
            ("deploy/templates/foundation.yaml", PulumiAssets.FoundationYamlTemplate),
            ("deploy/templates/container-app.yaml", PulumiAssets.ContainerAppYamlTemplate),
            ("deploy/templates/devslot-job.yaml", PulumiAssets.DevSlotJobYamlTemplate),
            ("deploy/templates/policy.yaml", PulumiAssets.PolicyYamlTemplate),
            ("deploy/templates/budget-kill-switch.yaml", PulumiAssets.BudgetKillSwitchYamlTemplate),
            ("scripts/az-retry.sh", PulumiAssets.AzRetryScript),
        };

        foreach (var (relativePath, embeddedContent) in files)
        {
            var fullPath = Path.Combine(Repository.Root, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(fullPath), $"Declarative IaC asset '{relativePath}' must exist.");
            var rawBytes = File.ReadAllBytes(fullPath);
            Assert.False(rawBytes.Contains((byte)'\r'), $"Declarative IaC asset '{relativePath}' must use LF line endings.");
            var diskText = File.ReadAllText(fullPath).ReplaceLineEndings("\n");
            Assert.Equal(diskText, embeddedContent);
        }

        var script = PulumiAssets.AzRetryScript;
        Assert.StartsWith("#!/bin/sh\n", script, StringComparison.Ordinal);
        Assert.Contains("az_retry()", script, StringComparison.Ordinal);
        Assert.Contains("az_stop_revisions()", script, StringComparison.Ordinal);
        Assert.Contains("az_start_revision()", script, StringComparison.Ordinal);
        Assert.Contains("sleep $((_az_attempt * 2))", script, StringComparison.Ordinal);
        Assert.Contains("*RevisionAlreadyInRequestedState*", script, StringComparison.Ordinal);
        Assert.Contains("*ResourceNotFound*|*ResourceGroupNotFound*", script, StringComparison.Ordinal);
    }

    [Fact]
    public void PulumiStackSynthesizerDoesNotHardcodeInlineAzRetryBash()
    {
        var kernelDir = Repository.ProjectNamed("IntoChat.OS.Kernel").Directory;
        var yamlSynthesizer = File.ReadAllText(Path.Combine(kernelDir, "Install", "PulumiStackSynthesizer.Yaml.cs"));
        var costGuardrailsSynthesizer = File.ReadAllText(Path.Combine(kernelDir, "Install", "PulumiStackSynthesizer.CostGuardrails.cs"));
        var dockerfile = File.ReadAllText(Path.Combine(kernelDir, "Dockerfile"));

        Assert.DoesNotContain("az_retry() {", yamlSynthesizer, StringComparison.Ordinal);
        Assert.DoesNotContain("Test-IsExcludedResourceGroup", costGuardrailsSynthesizer, StringComparison.Ordinal);
        Assert.DoesNotContain("Microsoft.App/sessionPools", costGuardrailsSynthesizer, StringComparison.Ordinal);
        Assert.DoesNotContain("Microsoft.App/managedEnvironments/workloadProfiles", costGuardrailsSynthesizer, StringComparison.Ordinal);
        Assert.Contains("PulumiAssets.", yamlSynthesizer, StringComparison.Ordinal);
        Assert.Contains("PulumiAssets.", costGuardrailsSynthesizer, StringComparison.Ordinal);
        Assert.Contains("COPY deploy/ ./deploy/", dockerfile, StringComparison.Ordinal);
        Assert.Contains("COPY scripts/ ./scripts/", dockerfile, StringComparison.Ordinal);
    }
}
