using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Aspire.Hosting;

public static class ResourceNames
{
    public const string Root = "intochat";
    public const string Os = "os";
    public const string OsGateway = "os-gateway";
    public const string RootIcon = "Home";
    public const string OsIcon = "Server";
    public const string OsGatewayIcon = "ArrowRouting";
    public const string LegacyOs = "OperatingSystem";
    public const string LegacyOsGateway = "OperatingSystem-front";
    public const string LegacyRoot = "Modules";

    public static string Shown(string moduleId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(moduleId);
        return moduleId == "webtools" ? "web" : moduleId;
    }

    public static string Icon(string moduleId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(moduleId);
        return moduleId switch
        {
            "ai" => "BrainCircuit",
            "aspire" => "Pulse",
            "devices" => "Phone",
            "github" => "BranchFork",
            "mcp" => "PlugConnected",
            "orleans" => "Organization",
            "sandbox" => "Box",
            "flutter" => "Desktop",
            "webtools" => "Globe",
            "postgres" or "clickhouse" => "Database",
            "playwright" => "WindowDevTools",
            "artcraft" => "Color",
            _ => "Apps",
        };
    }

    public static string Child(string moduleId, string child)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(child);
        return $"{Shown(moduleId)}-{child}";
    }

    public static string[] OsInstances(IDistributedApplicationBuilder builder, IReadOnlyList<string> instances)
    {
        ArgumentNullException.ThrowIfNull(instances);
        return PickOf<string[]>(
            builder,
            instances.Count == 1 ? [Os] : [.. instances.Select(instance => $"{Os}-{instance}")],
            [.. instances.Select(instance => $"{LegacyOs}-{instance}")]);
    }

    public static string OsFrontFor(IDistributedApplicationBuilder builder) => Pick(builder, OsGateway, LegacyOsGateway);
    public static string OsRoleFor(IDistributedApplicationBuilder builder) => Pick(builder, Os, LegacyOs);
    public static string RootFor(IDistributedApplicationBuilder builder, string legacyName) => Pick(builder, Root, legacyName);
    public static string NodeFor(IDistributedApplicationBuilder builder, string moduleId, string legacyName) => Pick(builder, Shown(moduleId), legacyName);
    public static string ChildFor(IDistributedApplicationBuilder builder, string moduleId, string child, string legacyName) => Pick(builder, Child(moduleId, child), legacyName);

    internal static string Pick(IDistributedApplicationBuilder builder, string runName, string legacyName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(legacyName);
        return PickOf(builder, runName, legacyName);
    }

    internal static string LegacyResource(string name) => $"{LegacyRoot}-{name}";

    internal static string LegacyDataVolume(IDistributedApplicationBuilder builder, string legacyResourceName, string suffix = "data")
    {
        ArgumentNullException.ThrowIfNull(builder);
        return VolumeNameGenerator.Generate(builder.CreateResourceBuilder(new ContainerResource(legacyResourceName)), suffix);
    }

    internal static string LegacyContainerSha8(string? appHostPathSha256)
        => appHostPathSha256 is { Length: >= 10 } ? appHostPathSha256[..8].ToLowerInvariant() : string.Empty;

    internal static IReadOnlyList<string> LegacyContainerNames(string sha8)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sha8);
        return [$"{LegacyResource("ollama")}-{sha8}", $"{LegacyResource("searxng")}-{sha8}"];
    }

    internal static IResourceBuilder<T> WithLegacyContainerCleanup<T>(this IResourceBuilder<T> resource, IDistributedApplicationBuilder builder)
        where T : ContainerResource
    {
        ArgumentNullException.ThrowIfNull(resource);
        ArgumentNullException.ThrowIfNull(builder);
        if (!builder.ExecutionContext.IsRunMode)
        {
            return resource;
        }

        var sha8 = LegacyContainerSha8(builder.Configuration["AppHost:PathSha256"]);
        return sha8.Length == 0
            ? resource
            : resource.OnBeforeResourceStarted((_, evt, ct) => TryRemoveLegacyContainersAsync(
                new RealDockerCli(),
                sha8,
                ct,
                evt.Services.GetService<ILoggerFactory>()?.CreateLogger(typeof(ResourceNames))));
    }

    private static async Task TryRemoveLegacyContainersAsync(IDockerCli docker, string sha8, CancellationToken cancellationToken, ILogger? logger)
    {
        var log = logger ?? NullLogger.Instance;
        try
        {
            var existing = await docker.ContainerNamesAsync(cancellationToken).ConfigureAwait(false);
            foreach (var name in LegacyContainerNames(sha8).Where(name => existing.Contains(name, StringComparer.Ordinal)))
            {
                await docker.RemoveContainerAsync(name, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "Could not remove containers left under their old names; starting anyway.");
        }
    }

    private static T PickOf<T>(IDistributedApplicationBuilder builder, T run, T legacy)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.ExecutionContext.IsPublishMode ? legacy : run;
    }
}
