using System.Text.RegularExpressions;
using IntoChat.OS.Modules.Infrastructure.Common;

namespace IntoChat.OS.Modules.ClickHouse;

internal static partial class ClickHouseQueryGuard
{
    public const string Reason = "Use one read-only SELECT (or WITH … SELECT). Comments, multiple statements, FORMAT/SETTINGS clauses and writes are not allowed.";
    private const int MaxLength = 20_000;

    private static readonly SqlMaskOptions MaskOptions = new(
        AllowBacktick: true,
        AllowBackslashEscapeInQuotes: true,
        RejectHash: true,
        RejectDollarExceptPositionalParam: true,
        PreserveDoubleQuotedIdentifierText: false,
        PreserveBacktickIdentifierText: false);

    public static void Validate(string sql)
    {
        if (string.IsNullOrWhiteSpace(sql))
        {
            throw new ArgumentException("SQL must not be blank. " + Reason, nameof(sql));
        }
        if (sql.Length > MaxLength)
        {
            throw new ArgumentException($"SQL exceeds {MaxLength} characters. " + Reason, nameof(sql));
        }

        var syntax = SqlReadOnlyGuard.MaskSqlSyntax(sql, MaskOptions, Reason);
        if (!ReadStatement().IsMatch(syntax) || WriteOrControl().IsMatch(syntax) || ExternalTableFunction().IsMatch(syntax))
        {
            throw new ArgumentException(Reason, nameof(sql));
        }
    }

    [GeneratedRegex(@"\A\s*(?:SELECT|WITH)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ReadStatement();

    [GeneratedRegex(@"\b(?:INSERT|UPDATE|DELETE|ALTER|DROP|CREATE|TRUNCATE|RENAME|ATTACH|DETACH|OPTIMIZE|SYSTEM|KILL|GRANT|REVOKE|SET|SETTINGS|FORMAT|EXCHANGE|MOVE)\b(?!\s*\()|\bINTO\s+OUTFILE\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex WriteOrControl();

    [GeneratedRegex(@"\b(?:url|s3|oss|cosn|gcs|azureBlobStorage|file|remote|remoteSecure|cluster|clusterAllReplicas|mysql|postgresql|mongodb|redis|sqlite|jdbc|odbc|hdfs|hive|input|executable|deltaLake|iceberg|hudi|ytsaurus|arrowFlight|timeSeries|loop|fuzzQuery|dictionary)(?:S3|Azure|HDFS|Local|Cluster)*\s*\(",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ExternalTableFunction();
}
