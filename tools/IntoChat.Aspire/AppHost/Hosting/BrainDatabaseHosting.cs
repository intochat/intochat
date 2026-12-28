using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Microsoft.Extensions.Configuration;

namespace IntoChat.Aspire.Hosting;

/// <summary>
/// Configures the unified Postgres-wire database backing for IntoChat OS in Aspire:
/// <list type="bullet">
///   <item><c>--db postgres</c> (or <c>IntoChatOS:Software:postgres:postgres:Enabled=true</c>): PostgreSQL 18 with <c>pgvector/pgvector:pg18</c> + <c>WithPgAdmin()</c>.</item>
///   <item><c>--db pgrust</c>: lightweight <c>ghcr.io/malisper/pgrust:v0.4-beta</c> Postgres-wire container.</item>
/// </list>
/// </summary>
public static class BrainDatabaseHosting
{
    public const string DefaultPostgresImage = "pgvector/pgvector";
    public const string DefaultPostgresTag = "pg18";
    public const string DefaultPgRustImage = "ghcr.io/malisper/pgrust";
    public const string DefaultPgRustTag = "v0.4-beta";
    public const string DatabaseName = "intochat-db";

    public static BrainDatabaseHandle? TryAddBrainDatabase(
        IDistributedApplicationBuilder builder,
        string[]? args = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var mode = ResolveMode(builder.Configuration, args);
        if (mode is null)
        {
            return null;
        }

        if (string.Equals(mode, "pgrust", StringComparison.OrdinalIgnoreCase))
        {
            var pgrust = builder.AddContainer("pgrust", DefaultPgRustImage, DefaultPgRustTag)
                .WithEndpoint(targetPort: 5432, name: "pgwire")
                .WithVolume("intochat-pgrust-data", "/var/lib/pgrust");
            return new BrainDatabaseHandle("pgrust", PostgresDatabase: null, PgRustContainer: pgrust);
        }

        var server = builder.AddPostgres("postgres")
            .WithImage(DefaultPostgresImage, DefaultPostgresTag)
            .WithDataVolume("intochat-postgres-data")
            .WithPgAdmin();
        var db = server.AddDatabase(DatabaseName);
        return new BrainDatabaseHandle("postgres", PostgresDatabase: db, PgRustContainer: null);
    }

    public static IResourceBuilder<TResource> AttachBrainDatabase<TResource>(
        this IResourceBuilder<TResource> resource,
        BrainDatabaseHandle? database)
        where TResource : IResourceWithEnvironment, IResourceWithWaitSupport
    {
        ArgumentNullException.ThrowIfNull(resource);
        if (database is null)
        {
            return resource;
        }

        if (database.PostgresDatabase is not null)
        {
            return resource
                .WithReference(database.PostgresDatabase)
                .WaitFor(database.PostgresDatabase);
        }

        if (database.PgRustContainer is not null)
        {
            var endpoint = database.PgRustContainer.GetEndpoint("pgwire");
            return resource
                .WaitFor(database.PgRustContainer)
                .WithEnvironment("IntoChatOS__Software__postgres__postgres__Engine", "pgrust")
                .WithEnvironment(
                    "IntoChatOS__Software__postgres__postgres__ConnectionString",
                    ReferenceExpression.Create($"Host={endpoint.Property(EndpointProperty.Host)};Port={endpoint.Property(EndpointProperty.Port)};Database=intochat;Username=postgres;Password=postgres"));
        }

        return resource;
    }

    internal static string? ResolveMode(IConfiguration config, string[]? args)
    {
        if (args is not null)
        {
            for (var i = 0; i < args.Length; i++)
            {
                var arg = args[i];
                if (string.Equals(arg, "--db", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    return args[i + 1].Trim();
                }

                if (arg.StartsWith("--db=", StringComparison.OrdinalIgnoreCase))
                {
                    return arg["--db=".Length..].Trim();
                }
            }
        }

        var configured = config["IntoChatOS:Storage:Db"] ?? config["IntoChatOS:Dev:Db"];
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return configured.Trim();
        }

        var enabled = config["IntoChatOS:Software:postgres:postgres:Enabled"] ?? config["IntoChatOS:Postgres:Enabled"];
        return string.Equals(enabled?.Trim(), "true", StringComparison.OrdinalIgnoreCase) ? "postgres" : null;
    }
}

public sealed record BrainDatabaseHandle(
    string Mode,
    IResourceBuilder<PostgresDatabaseResource>? PostgresDatabase,
    IResourceBuilder<ContainerResource>? PgRustContainer);
