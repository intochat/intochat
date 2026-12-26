using IntoChat.Sdk.Cloud.Mesh;
using Reqnroll;
using Xunit;

namespace IntoChat.Software.Mesh.Specs;

[Binding]
public sealed class MeshSteps
{
    private SoftwareDescriptor? _descriptor;

    [Given("the Mesh software package descriptor")]
    public void GivenDescriptor() => _descriptor = MeshSoftware.Descriptor;

    [Then("the package id is {string}")]
    public void ThenPackageIdIs(string expected)
    {
        Assert.NotNull(_descriptor);
        Assert.Equal(expected, _descriptor!.Id.ToString());
    }
}
