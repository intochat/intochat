using Reqnroll;
using Xunit;

namespace IntoChat.Settings.Specs;

[Binding]
public sealed class SettingsSteps
{
    private SoftwareDescriptor? _descriptor;

    [Given("the Settings software package descriptor")]
    public void GivenDescriptor() => _descriptor = SettingsPackage.Descriptor;

    [Then("the package id is {string}")]
    public void ThenPackageIdIs(string expected)
    {
        Assert.NotNull(_descriptor);
        Assert.Equal(expected, _descriptor!.Id.ToString());
    }
}
