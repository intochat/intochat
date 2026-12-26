namespace Salesforce.Software.Crm.Internal;

internal static class SoqlReadOnlyGuard
{
    private static readonly string[] ForbiddenKeywords =
    [
        "INSERT", "UPDATE", "DELETE", "UPSERT", "MERGE", "UNDELETE", "DROP",
    ];

    public static void EnsureReadOnly(string soql)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(soql);
        var trimmed = soql.Trim();
        if (!trimmed.StartsWith("SELECT ", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("SOQL read-only queries must start with SELECT.");
        }

        if (trimmed.Contains(';'))
        {
            throw new InvalidOperationException("Multi-statement SOQL is forbidden.");
        }

        foreach (var token in trimmed.Split([' ', '\t', '\r', '\n', '(', ')'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (Array.Exists(ForbiddenKeywords, k => string.Equals(k, token, StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidOperationException($"Mutating SOQL keyword '{token}' is forbidden.");
            }
        }
    }
}
