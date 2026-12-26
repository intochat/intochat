using System.Text;

namespace Postgres.Software.Postgres.Contracts;

public sealed class PostgresModuleOptions
{
    public bool Enabled { get; set; }
    public string? ConnectionString { get; set; }
    public string? DatabaseName { get; set; }

    public static string DeriveDatabaseName(string deploymentName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deploymentName);
        var sb = new StringBuilder("intochat_");
        foreach (var ch in deploymentName.Trim().ToLowerInvariant())
        {
            if (char.IsAsciiLetterOrDigit(ch))
            {
                sb.Append(ch);
            }
            else if (sb[^1] != '_')
            {
                sb.Append('_');
            }
        }

        return sb.ToString().TrimEnd('_');
    }
}
