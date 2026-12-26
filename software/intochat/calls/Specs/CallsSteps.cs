using Reqnroll;
using Xunit;

namespace IntoChat.Software.Calls.Specs;

[Binding]
public sealed class CallsSteps
{
    private SoftwareDescriptor? _descriptor;

    [Given("the Calls software package descriptor")]
    public void GivenDescriptor() => _descriptor = CallsSoftware.Descriptor;

    [Then("the package id is {string}")]
    public void ThenPackageIdIs(string expected)
    {
        Assert.NotNull(_descriptor);
        Assert.Equal(expected, _descriptor!.Id.ToString());
    }
}
