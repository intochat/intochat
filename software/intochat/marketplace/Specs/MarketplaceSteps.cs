using Reqnroll;
using Xunit;

namespace IntoChat.Software.Marketplace.Specs;

[Binding]
public sealed class MarketplaceSteps
{
    private SoftwareDescriptor? _descriptor;

    [Given("the Marketplace software package descriptor")]
    public void GivenDescriptor() => _descriptor = MarketplacePackage.Descriptor;

    [Then("the package id is {string}")]
    public void ThenPackageIdIs(string expected)
    {
        Assert.NotNull(_descriptor);
        Assert.Equal(expected, _descriptor!.Id.ToString());
    }
}
