using Postgres.Software.Postgres.Contracts;
using Reqnroll;
using Xunit;

namespace Postgres.Software.Postgres.Specs;

[Binding]
public sealed class PostgresSteps
{
    private string? _derived;

    [When("PostgresModuleOptions derives a database name for {string}")]
    public void WhenDerivesDatabaseName(string deploymentName)
    {
        _derived = PostgresModuleOptions.DeriveDatabaseName(deploymentName);
    }

    [Then("the derived database name is {string}")]
    public void ThenDerivedDatabaseNameIs(string expected)
    {
        Assert.Equal(expected, _derived);
    }

    [Then("PostgresSoftware has package id {string}")]
    public void ThenPostgresSoftwareHasPackageId(string expected)
    {
        Assert.Equal(expected, PostgresSoftware.PackageId.ToString());
    }
}
