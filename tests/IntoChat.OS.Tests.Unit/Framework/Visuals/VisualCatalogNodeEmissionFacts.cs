using IntoChat.OS.Host.Visuals;

namespace IntoChat.OS.Tests.Unit.Framework.Visuals;

public sealed class VisualCatalogNodeEmissionFacts
{
    [Fact]
    public void VisualCatalogEmitsIconLabelAndHexAccentForEveryAllowlistedKeyAndApproval()
    {
        foreach (var iconKey in VisualCatalog.AllIconKeys)
        {
            var visual = VisualCatalog.ForContract(iconKey);
            Assert.Equal(iconKey, visual.IconKey);
            Assert.False(string.IsNullOrWhiteSpace(visual.Label));
            Assert.StartsWith("#", visual.AccentHex, StringComparison.Ordinal);
        }

        var githubApproval = VisualCatalog.ForApproval("change-42");
        Assert.Equal(("GitHub", "brand:github"), (githubApproval.Label, githubApproval.IconKey));
        Assert.StartsWith("#", githubApproval.AccentHex, StringComparison.Ordinal);

        var genericApproval = VisualCatalog.ForApproval(null);
        Assert.Equal("capability:shield", genericApproval.IconKey);
        Assert.StartsWith("#", genericApproval.AccentHex, StringComparison.Ordinal);

        var aspireBrand = VisualCatalog.ForContract("IAspire");
        Assert.Equal("Aspire", aspireBrand.Label);
        Assert.Equal("brand:aspire", aspireBrand.IconKey);
        Assert.Equal("#512BD4", aspireBrand.AccentHex);
    }
}
