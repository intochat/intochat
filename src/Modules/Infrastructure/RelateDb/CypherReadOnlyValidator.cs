using System.Text.RegularExpressions;
using IntoChat.OS.Modules.Infrastructure.Common;

namespace IntoChat.OS.Modules.RelateDb;

internal static partial class CypherReadOnlyValidator
{
    private const string Reason = "Read-only Cypher queries cannot contain write clauses, schema modifications, comments, or multiple statements.";

    private static readonly SqlMaskOptions MaskOptions = new(
        AllowBacktick: true,
        AllowBackslashEscapeInQuotes: true,
        RejectSlashSlashComment: true);

    public static void EnsureReadOnly(string cypher)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cypher);
        string syntax;
        try
        {
            syntax = SqlReadOnlyGuard.MaskSqlSyntax(cypher.Trim().TrimEnd(';'), MaskOptions, Reason);
        }
        catch (ArgumentException ex)
        {
            throw new InvalidOperationException(ex.Message, ex);
        }

        if (MutatingKeyword().IsMatch(syntax))
        {
            throw new InvalidOperationException(Reason);
        }
    }

    [GeneratedRegex(@"\b(?:CREATE|MERGE|DELETE|DETACH|SET|REMOVE|DROP|ALTER|COPY|CALL|FOREACH|LOAD)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MutatingKeyword();
}
