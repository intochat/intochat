using Microsoft.Extensions.Options;
using Qdrant.Software.Qdrant.Contracts;
using Reqnroll;
using Xunit;

namespace Qdrant.Software.Qdrant.Specs;

[Binding]
public sealed class QdrantSteps
{
    private QdrantSoftware? _software;

    [Given("QdrantSoftware is inspected")]
    public void GivenQdrantSoftwareIsInspected()
    {
        _software = new QdrantSoftware();
    }

    [Then("QdrantSoftware has package id {string}")]
    public void ThenQdrantSoftwareHasPackageId(string expected)
    {
        Assert.NotNull(_software);
        Assert.Equal(expected, QdrantSoftware.PackageId.ToString());
    }

    [Then("QdrantOptions defaults are valid")]
    public void ThenQdrantOptionsDefaultsAreValid()
    {
        var validator = new QdrantOptionsValidator();
        Assert.Equal(ValidateOptionsResult.Success, validator.Validate(null, new QdrantOptions()));
    }
}
