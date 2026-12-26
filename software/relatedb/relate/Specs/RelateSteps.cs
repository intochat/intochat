using IntoChat.Sdk.Data;
using Reqnroll;
using Xunit;

namespace RelateDb.Software.Relate.Specs;

[Binding]
public sealed class RelateSteps
{
    private Exception? _caught;

    [When("a Cypher write query {string} is validated by CypherReadOnlyGuard")]
    public void WhenACypherWriteQueryIsValidated(string cypher)
    {
        try
        {
            CypherReadOnlyGuard.EnsureReadOnly(cypher);
        }
        catch (InvalidOperationException ex)
        {
            _caught = ex;
        }
    }

    [Then("CypherReadOnlyGuard rejects the query as non-read-only")]
    public void ThenCypherReadOnlyGuardRejects()
    {
        Assert.IsType<InvalidOperationException>(_caught);
    }

    [Then("RelateSoftware has package id {string}")]
    public void ThenRelateSoftwareHasPackageId(string expected)
    {
        Assert.Equal(expected, RelateSoftware.PackageId.ToString());
    }
}
