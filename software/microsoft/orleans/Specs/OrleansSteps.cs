using Orleans;
using Orleans.Concurrency;
using Orleans.Runtime;
using Reqnroll;
using Xunit;

namespace Microsoft.Software.Orleans.Specs;

[Binding]
public sealed class OrleansSteps
{
    private SoftwareDescriptor? _descriptor;

    [Given("the Orleans software package descriptor")]
    public void GivenDescriptor() => _descriptor = OrleansSoftware.Descriptor;

    [Then("the package id is {string}")]
    public void ThenPackageIdIs(string expected)
    {
        Assert.NotNull(_descriptor);
        Assert.Equal(expected, _descriptor!.Id.ToString());
    }
}
