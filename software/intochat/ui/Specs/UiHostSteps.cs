using Reqnroll;
using Xunit;

namespace IntoChat.UI.Host.Specs;

[Binding]
public sealed class UiHostSteps
{
    private SoftwareDescriptor? _descriptor;

    [Given("the UI Host software package descriptor")]
    public void GivenDescriptor() => _descriptor = UiHostPackage.Descriptor;

    [Then("the package id is {string}")]
    public void ThenPackageIdIs(string expected)
    {
        Assert.NotNull(_descriptor);
        Assert.Equal(expected, _descriptor!.Id.ToString());
    }
}
