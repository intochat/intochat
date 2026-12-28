using System.Text;

namespace Postgres.Software.Postgres.Contracts;

public sealed class PostgresModuleOptions
{
    public const string EnginePgRust = "pgrust";
    public const string EnginePostgres18 = "postgres18";

    public bool Enabled { get; set; }
    public string? ConnectionString { get; set; }
    public string? DatabaseName { get; set; }
    public string Engine { get; set; } = DefaultEngineForCurrentOs();
    public bool AutoStartLocalSidecar { get; set; }
    public string? BinaryDirectory { get; set; }
    public string? DataDirectory { get; set; }
    public int LocalPort { get; set; } = 54329;

    public static string DefaultEngineForCurrentOs()
        => OperatingSystem.IsWindows() ? EnginePostgres18 : EnginePgRust;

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
