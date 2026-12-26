using IntoChat.Sdk.Data;
using Reqnroll;
using Xunit;

namespace Sqlite.Software.Sqlite.Specs;

[Binding]
public sealed class SqliteSteps
{
    private Exception? _caught;

    [When("a SQL write query {string} is validated by SqlReadOnlyGuard")]
    public void WhenASqlWriteQueryIsValidated(string sql)
    {
        try
        {
            SqlReadOnlyGuard.EnsureReadOnly(sql);
        }
        catch (InvalidOperationException ex)
        {
            _caught = ex;
        }
    }

    [Then("SqlReadOnlyGuard rejects the SQL query")]
    public void ThenSqlReadOnlyGuardRejects()
    {
        Assert.IsType<InvalidOperationException>(_caught);
    }

    [Then("SqliteSoftware has package id {string}")]
    public void ThenSqliteSoftwareHasPackageId(string expected)
    {
        Assert.Equal(expected, SqliteSoftware.PackageId.ToString());
    }
}
