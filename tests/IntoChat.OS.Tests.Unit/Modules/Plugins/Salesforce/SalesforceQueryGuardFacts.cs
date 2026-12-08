namespace IntoChat.OS.Modules.Salesforce.Tests.Unit;

public sealed class SalesforceQueryGuardFacts
{
    [Fact]
    public void ValidatesBoundedSelectsAndRejectsUnboundedLockingOrMalformedQueries()
    {
        string[] valid =
        [
            "SELECT Id FROM Account WHERE Name = 'x' LIMIT 10",
            "select Id from Account a where a.Id != null limit 5 offset 10",
            "SELECT Id, (SELECT Id FROM Contacts) FROM Account WHERE Id != null LIMIT 1",
        ];
        Assert.All(valid, SalesforceQueryGuard.Validate);

        string[] invalid =
        [
            "SELECT Id FROM Account LIMIT 10", "SELECT Id FROM Account WHERE Id != null",
            "SELECT Id FROM Account WHERE Id != null LIMIT 0", "SELECT Id FROM Account WHERE Id != null LIMIT 5; DELETE",
            "SELECT Id FROM Account WHERE Id != null LIMIT 5 -- c", "SELECT Id FROM Account WHERE Id != null LIMIT 5 /* c */",
            "SELECT Id FROM Account WHERE Id != null LIMIT 5 FOR UPDATE", "SELECT Id FROM Account WHERE Id != null LIMIT 5 for view",
            "SELECT Id FROM Account WHERE Id != null LIMIT 5)", "SELECT Id FROM Account WHERE (Id != null LIMIT 5",
            "SELECT Id FROM Account WHERE Name = 'open LIMIT 5",
        ];
        Assert.All(invalid, query => Assert.Throws<ArgumentException>(() => SalesforceQueryGuard.Validate(query)));
    }

    [Fact]
    public void AWhereOrLimitHiddenInsideALiteralOrSubqueryDoesNotCount()
    {
        Assert.Throws<ArgumentException>(() => SalesforceQueryGuard.Validate("SELECT Id FROM Account WHERE Id != null AND Name = 'x' LIMIT 'LIMIT 5'"));
        Assert.Throws<ArgumentException>(() => SalesforceQueryGuard.Validate("SELECT Id, (SELECT Id FROM Contacts WHERE Id != null LIMIT 1) FROM Account"));
    }

    [Fact]
    public void BlankAndOverlongQueriesAreRejected()
    {
        Assert.ThrowsAny<ArgumentException>(() => SalesforceQueryGuard.Validate(" "));
        Assert.Throws<ArgumentException>(() => SalesforceQueryGuard.Validate("SELECT Id FROM Account WHERE Id != null LIMIT 1 " + new string(' ', 20_001)));
    }
}
