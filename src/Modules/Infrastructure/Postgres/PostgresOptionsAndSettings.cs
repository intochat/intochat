using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using DigitalBrain.Modules.Options;
using Npgsql;

namespace IntoChat.OS.Modules.Postgres;

public enum PostgresIsolation { Shared, DatabasePerBrain }

public sealed class PostgresModuleOptions : IModuleOptions
{
    public string ConnectionName { get; set; } = "postgres";
    public PostgresIsolation Isolation { get; set; } = PostgresIsolation.Shared;
    public PostgresResourceOptions Hosting { get; set; } = new();

    public static string DeriveDatabaseName(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        var normalized = id.Trim().ToLowerInvariant();
        return "brain_" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)))[..16];
    }

    public PostgresModuleOptions WithConnection(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ConnectionName = name;
        Hosting.Enabled = false;
        return this;
    }

    public PostgresModuleOptions WithPostgres(Action<PostgresResourceOptions>? configure = null)
    {
        Hosting.Enabled = true;
        configure?.Invoke(Hosting);
        return this;
    }

    public void Validate()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ConnectionName);
        ArgumentNullException.ThrowIfNull(Hosting);
        ArgumentException.ThrowIfNullOrWhiteSpace(Hosting.DatabaseName);
    }
}

public sealed class PostgresResourceOptions
{
    public bool Enabled { get; set; }
    public string DatabaseName { get; set; } = "postgres";
    public bool PersistentStorage { get; set; } = true;
}

internal static class PostgresTypeMap
{
    public const string Text = "text";
    public const string Number = "number";
    public const string Date = "date";
    public const string Boolean = "boolean";

    public static string ToTableType(string type) => type switch
    {
        Text or Number or Date or Boolean => type,
        "bool" => Boolean,
        "int2" or "int4" or "int8" or "smallint" or "integer" or "bigint" or
        "float4" or "float8" or "real" or "double precision" or "numeric" or "decimal" or "money" => Number,
        _ => Text,
    };
}

internal static class PostgresConnectionSettings
{
    public static NpgsqlConnectionStringBuilder Parse(string connection)
    {
        try
        {
            var settings = connection.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase) ||
                connection.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase)
                ? FromUri(new Uri(connection))
                : new NpgsqlConnectionStringBuilder(connection);
            if (string.IsNullOrWhiteSpace(settings.Host)) { throw new ArgumentException("Host is required."); }
            settings.IncludeErrorDetail = false;
            settings.LogParameters = false;
            settings.PersistSecurityInfo = false;
            settings.CommandTimeout = 15;
            settings.Timeout = 10;
            settings.MaxAutoPrepare = 0;
            return settings;
        }
        catch (Exception error) when (error is ArgumentException or FormatException or OverflowException)
        {
            throw new InvalidOperationException("The Postgres integration credential must be a PostgreSQL URI or an Npgsql connection string (Host=...;Database=...;Username=...;Password=...).");
        }
    }

    public static NpgsqlDataSource BuildDataSource(string connectionString, string name)
        => new NpgsqlDataSourceBuilder(connectionString) { Name = name }.Build();

    private static NpgsqlConnectionStringBuilder FromUri(Uri uri)
    {
        var credentials = uri.UserInfo.Split(':', 2);
        var settings = new NpgsqlConnectionStringBuilder
        {
            Host = uri.Host,
            Port = uri.Port < 0 ? 5432 : uri.Port,
            Database = Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/')),
            Username = Uri.UnescapeDataString(credentials[0]),
            Password = credentials.Length == 2 ? Uri.UnescapeDataString(credentials[1]) : null,
            SslMode = SslMode.Require,
        };
        foreach (var part in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            ApplyUriQueryParameter(settings, part);
        }
        return settings;
    }

    private static void ApplyUriQueryParameter(NpgsqlConnectionStringBuilder settings, string part)
    {
        var pair = part.Split('=', 2);
        if (pair.Length != 2) { throw new FormatException(); }
        var key = Uri.UnescapeDataString(pair[0]);
        var value = Uri.UnescapeDataString(pair[1]);
        switch (key.ToLowerInvariant())
        {
            case "sslmode": settings.SslMode = Enum.Parse<SslMode>(value.Replace("-", "", StringComparison.Ordinal), ignoreCase: true); break;
            case "connect_timeout": settings.Timeout = int.Parse(value, CultureInfo.InvariantCulture); break;
            case "application_name": settings.ApplicationName = value; break;
            case "options": settings.Options = value; break;
            default: settings[key] = value; break;
        }
    }
}
