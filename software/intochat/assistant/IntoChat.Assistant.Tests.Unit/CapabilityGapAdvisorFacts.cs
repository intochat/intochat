using System.Diagnostics;
using System.Text.Json;
using Xunit;

namespace IntoChat.Assistant.Tests.Unit;

public sealed class CapabilityGapAdvisorFacts
{
    [Fact]
    public void EvaluateProposals_MatchesAllSupportedExtensionsAndRequiresConsent()
    {
        var advisor = new CapabilityGapAdvisor();
        var files = new[]
        {
            "bracket.step",
            "surface.iges",
            "plan.dwg",
            "poster.psd",
            "budget.xlsx",
            "events.parquet",
            "wood.sbsar",
            "shot.dng",
            "canon.cr3",
            "cut.fcproj",
            "brochure.idml",
            "asset.glb",
        };

        var sw = Stopwatch.StartNew();
        var proposals = advisor.EvaluateProposals(files, capabilityTokens: null);
        sw.Stop();

        Assert.True(sw.ElapsedMilliseconds < 25, $"Expected < 25ms, got {sw.ElapsedMilliseconds}ms.");
        Assert.NotEmpty(proposals);
        Assert.All(proposals, static p =>
        {
            Assert.True(p.RequiresUserConsent);
            Assert.False(string.IsNullOrWhiteSpace(p.RecommendedPackageId));
            Assert.NotEmpty(p.RequestedPermissions);
            var json = p.ToEmbedPayloadJson();
            using var doc = JsonDocument.Parse(json);
            Assert.Equal(p.RecommendedPackageId, doc.RootElement.GetProperty("recommendedPackageId").GetString());
            Assert.True(doc.RootElement.GetProperty("requiresUserConsent").GetBoolean());
        });
    }

    [Fact]
    public void EvaluateProposals_MatchesAllSupportedCapabilityTokensAndDeduplicates()
    {
        var advisor = new CapabilityGapAdvisor();
        var tokens = new[] { "cad", "spreadsheet", "3d-mesh", "raw-photo", "video-edit", "layout", "1password", "salesforce" };

        var proposals = advisor.EvaluateProposals(["part.step"], tokens);

        Assert.Equal(8, proposals.Length);
        Assert.Contains(proposals, static p => p.RecommendedPackageId == "intochat/connector-1password");
        Assert.Contains(proposals, static p => p.RecommendedPackageId == "intochat/connector-salesforce");
    }

    [Fact]
    public void EvaluateProposals_UnknownInputsReturnEmpty()
    {
        var advisor = new CapabilityGapAdvisor();
        var proposals = advisor.EvaluateProposals(["readme.txt", ".md"], ["unknown-token"]);
        Assert.Empty(proposals);
    }
}
