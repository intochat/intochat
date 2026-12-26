using IntoChat.Software.Knowledge.Contracts;
using Microsoft.Extensions.Options;
using Reqnroll;
using Xunit;

namespace IntoChat.Software.Knowledge.Specs;

[Binding]
public sealed class KnowledgeSteps
{
    private KnowledgeSoftware? _software;

    [Given("the Knowledge software package is inspected")]
    public void GivenTheKnowledgeSoftwarePackageIsInspected()
    {
        _software = new KnowledgeSoftware();
    }

    [Then("KnowledgeSoftware has package id {string}")]
    public void ThenKnowledgeSoftwareHasPackageId(string expected)
    {
        Assert.NotNull(_software);
        Assert.Equal(expected, KnowledgeSoftware.PackageId.ToString());
    }

    [Then("KnowledgeOptions defaults are valid")]
    public void ThenKnowledgeOptionsDefaultsAreValid()
    {
        var validator = new KnowledgeOptionsValidator();
        var result = validator.Validate(null, new KnowledgeOptions());
        Assert.Equal(ValidateOptionsResult.Success, result);
    }
}
