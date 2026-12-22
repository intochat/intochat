using System.Reflection;
using IntoChat.OS.Capabilities.Connections.Connectors;
using IntoChat.OS.Modules;
using IntoChat.OS.Modules.Configuration;
using IntoChat.OS.Modules.Options;
using IntoChat.OS.Modules.ClickHouse;
using IntoChat.OS.Modules.Postgres;
using Microsoft.Extensions.Configuration;

namespace IntoChat.OS.Aspire.Hosting;

public static class ManifestHostingProjector
{
    public static IntoChatOSBuilder Project(IntoChatOSBuilder brain, Type moduleType)
    {
        ArgumentNullException.ThrowIfNull(brain);
        ArgumentNullException.ThrowIfNull(moduleType);
        return Project(brain, ModuleCatalog.Resolve(moduleType));
    }

    public static IntoChatOSBuilder Project(IntoChatOSBuilder brain, ModuleDescriptor descriptor, string? targetModuleId = null)
    {
        ArgumentNullException.ThrowIfNull(brain);
        ArgumentNullException.ThrowIfNull(descriptor);
        var moduleId = !string.IsNullOrWhiteSpace(targetModuleId) ? targetModuleId! : descriptor.Id.Value;
        if (string.IsNullOrWhiteSpace(moduleId))
        {
            return brain;
        }

        ProjectInfrastructure(brain, moduleId, descriptor, targetModuleId);
        return brain;
    }

    private static void ProjectInfrastructure(IntoChatOSBuilder brain, string moduleId, ModuleDescriptor descriptor, string? targetFilter)
    {
        var config = brain.GetModuleConfiguration(moduleId);
        foreach (var need in descriptor.Needs)
        {
            if (targetFilter is not null && !string.Equals(need.Name, targetFilter, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (need.Kind == NeedKind.State && string.Equals(need.Name, "postgres", StringComparison.OrdinalIgnoreCase))
            {
                ProjectPostgres(brain, config);
            }
            else if (need.Kind == NeedKind.State && string.Equals(need.Name, "clickhouse", StringComparison.OrdinalIgnoreCase))
            {
                ProjectClickHouse(brain, config);
            }
            else if (need.Kind == NeedKind.Sandbox && need.Image is { Length: > 0 } image && need.Name is { Length: > 0 } name)
            {
                var container = brain.ApplicationBuilder.AddContainer(brain.ResourceName(name), image)
                    .WithParentRelationship(brain.GetOrAddModuleNode(moduleId));
                brain.RequireHealthyBeforeStart(container.Resource);
            }
        }
    }

    private static void ProjectPostgres(IntoChatOSBuilder brain, IConfiguration config)
    {
        var options = config.GetModuleOptions<PostgresModuleOptions>("postgres");
        var moduleNode = brain.GetOrAddModuleNode("postgres");
        if (options.Hosting.Enabled && !string.IsNullOrWhiteSpace(options.Hosting.DatabaseName) && !brain.ApplicationBuilder.ExecutionContext.IsPublishMode)
        {
            var server = brain.ApplicationBuilder.AddPostgres(brain.ResourceName("postgres-server"))
                .WithParentRelationship(moduleNode)
                .WithRepl();
            if (options.Hosting.PersistentStorage)
            {
                server.WithDataVolume(ResourceNames.LegacyDataVolume(brain.ApplicationBuilder, ResourceNames.LegacyResource("postgres-server")))
                    .WithLifetime(ContainerLifetime.Persistent);
            }

            brain.AddProjection(new PostgresProjection(server, server.AddDatabase(brain.ResourceName("postgres-database"), options.Hosting.DatabaseName)));
            return;
        }

        var connection = brain.ApplicationBuilder.AddParameter(brain.ResourceName("postgres-connection"), () =>
            HostConfiguration.Parameter(brain.ApplicationBuilder.Configuration, "postgres-connection")
            ?? HostConfiguration.IntegrationValue(brain.ApplicationBuilder.Configuration, "postgres", "ConnectionString")
            ?? throw new InvalidOperationException($"Connection string '{options.ConnectionName}' is required."), secret: true)
            .WithParentRelationship(moduleNode);
        brain.AddProjection(new PostgresExternalProjection(connection));
    }

    private static void ProjectClickHouse(IntoChatOSBuilder brain, IConfiguration config)
    {
        var options = config.GetModuleOptions<ClickHouseModuleOptions>("clickhouse");
        if (!options.Hosting.Enabled)
        {
            return;
        }

        var server = brain.ApplicationBuilder.AddClickHouse(brain.ResourceName("clickhouse-server"))
            .WithParentRelationship(brain.Resource)
            .WithUrlForEndpoint("http", static endpoint => new ResourceUrlAnnotation
            {
                Url = "/play",
                DisplayText = "ClickHouse Play",
                Endpoint = endpoint,
            });
        if (options.Hosting.PersistentStorage)
        {
            server.WithDataVolume(ResourceNames.LegacyDataVolume(brain.ApplicationBuilder, ResourceNames.LegacyResource("clickhouse-server")))
                .WithLifetime(ContainerLifetime.Persistent);
        }

        var database = server.AddDatabase(brain.ResourceName("clickhouse-database"), options.DatabaseName);
        if (options.Hosting.AlwaysRunInitScripts)
        {
            server.WithEnvironment("CLICKHOUSE_ALWAYS_RUN_INITDB_SCRIPTS", "1");
        }

        brain.AddProjection(new ClickHouseProjection(database));
    }

    private sealed class PostgresProjection(IResourceBuilder<PostgresServerResource> server, IResourceBuilder<PostgresDatabaseResource> database)
        : IntoChatOSModuleProjection
    {
        public override void Apply<TResource>(IResourceBuilder<TResource> builder)
        {
            ArgumentNullException.ThrowIfNull(builder);
            var connectionStringKey = ModuleConfiguration.EnvironmentName(IntegrationSchema.Key("postgres", "ConnectionString"));
            builder.WithEnvironment(connectionStringKey, database.Resource.ConnectionStringExpression)
                .WithEnvironment(ModuleConfiguration.EnvironmentName(ModuleConfiguration.ModuleOptionsSection("postgres"), "Isolation"), "DatabasePerBrain")
                .WithAnnotation(new WaitAnnotation(database.Resource, WaitType.WaitUntilHealthy, exitCode: 0));
            var serverResource = server.Resource;
            var adminKey = ModuleConfiguration.EnvironmentName(IntegrationSchema.Key("postgres", "AdminConnection"));
            builder.WithEnvironment(context => context.EnvironmentVariables[adminKey] = serverResource.ConnectionStringExpression);
        }
    }

    private sealed class PostgresExternalProjection(IResourceBuilder<ParameterResource> connection) : IntoChatOSModuleProjection
    {
        public override void Apply<TResource>(IResourceBuilder<TResource> builder)
        {
            ArgumentNullException.ThrowIfNull(builder);
            builder.WithEnvironment(ModuleConfiguration.EnvironmentName(IntegrationSchema.Key("postgres", "ConnectionString")), connection);
        }
    }

    private sealed class ClickHouseProjection(IResourceBuilder<ClickHouseDatabaseResource> database) : IntoChatOSModuleProjection
    {
        public override void Apply<TResource>(IResourceBuilder<TResource> builder)
        {
            ArgumentNullException.ThrowIfNull(builder);
            builder
                .WithEnvironment(ModuleConfiguration.EnvironmentName(IntegrationSchema.Key("clickhouse", "ConnectionString")), database.Resource.ConnectionStringExpression)
                .WithEnvironment(ModuleConfiguration.EnvironmentName(ModuleConfiguration.ModuleSection("clickhouse") + ":Secrets:connection-string"), database.Resource.ConnectionStringExpression)
                .WithAnnotation(new WaitAnnotation(database.Resource, WaitType.WaitUntilHealthy, exitCode: 0));
        }
    }
}
