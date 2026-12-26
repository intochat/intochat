using System.Globalization;
using Aspire.Hosting.Yarp;
using Aspire.Hosting.Yarp.Transforms;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Host.Configuration;
using IntoChat.Software;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Sdk.Tools;
using AspireSdk = Aspire;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Aspire.Hosting;

public interface ISoftwareResourceProjection
{
    void Apply<TResource>(IResourceBuilder<TResource> builder)
        where TResource : IResourceWithEnvironment, IResourceWithEndpoints;
}

public static class KernelGatewayHosting
{
    public const string KernelReplicasKey = "IntoChatOS:Kernel:Replicas";
    public static readonly string[] Instances = ["a"];
    public static readonly string[] SovereignClusterInstances = ["a", "b"];
    public const string HealthPath = HostProbePaths.Ready;
    private const string HealthyOnly = "HealthyAndUnknown";

    public static readonly TimeSpan FrontActivityTimeout = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan ProbeInterval = TimeSpan.FromSeconds(1);
    public static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(3);
    public static readonly TimeSpan Reactivation = TimeSpan.FromSeconds(5);
    public const int ConsecutiveFailures = 2;
    public static readonly TimeSpan DrainDelay = (ProbeInterval + ProbeTimeout) * ConsecutiveFailures;
    public static string DrainDelayVariable => SoftwareConfiguration.EnvironmentName("IntoChatOS:Http:DrainDelay");

    public const string OtlpHttpEndpoint = "ASPIRE_DASHBOARD_OTLP_HTTP_ENDPOINT_URL";
    public const string AspNetCoreContentRoot = "ASPNETCORE_CONTENTROOT";
    public const string DotnetContentRoot = "DOTNET_CONTENTROOT";
    public static readonly string[] ModelIntegrations = ["openai", "anthropic", "google", "xai", "openrouter", "typesafe"];

    public static string CandidateModelVariable => SoftwareConfiguration.EnvironmentName(AspireModule.Integration.Key(AspireModule.CandidateModelField));
    public static string IntegrationVariable(string id, string field) => IntegrationSchema.EnvironmentName(id, field);
    public static string FrontsVariable => SoftwareConfiguration.EnvironmentName(AspireModule.Integration.Key(AspireModule.FrontsField));

    public static void ConfigureBridge(IntoChatOSBuilder brain)
    {
        ArgumentNullException.ThrowIfNull(brain);
        brain.AddProjection(new WorkdirProjection(WorkdirOf(brain.ApplicationBuilder)));
        if ((brain.ApplicationBuilder.Configuration[OtlpHttpEndpoint] ?? Environment.GetEnvironmentVariable(OtlpHttpEndpoint)) is { Length: > 0 } otlp)
        {
            brain.AddProjection(new VariableProjection(OtlpHttpEndpoint, otlp));
        }

        if (brain.ApplicationBuilder.ExecutionContext.IsRunMode)
        {
            var socketPath = CreateBridgeSocketPath();
            brain.ApplicationBuilder.Services.TryAddSingleton(new AspireBridgeEndpoint(socketPath));
            _ = AspireBridgeSecrets.Of(brain.ApplicationBuilder.Services);
            _ = brain.ApplicationBuilder.Services.AddHostedService<AspireBridgeServer>();
            brain.AddProjection(new VariableProjection(AspireBridgeProtocol.SocketPathVariable, socketPath));
        }
    }

    private static string CreateBridgeSocketPath()
    {
        var fileName = $"ic-asp-{Guid.NewGuid():N}"[..19] + ".sock";
        var primary = Path.Combine(Path.GetTempPath(), fileName);
        if (primary.Length <= 100) { return primary; }

        var localTemp = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Temp");
        if (!string.IsNullOrWhiteSpace(localTemp))
        {
            _ = Directory.CreateDirectory(localTemp);
            var candidate = Path.Combine(localTemp, fileName);
            if (candidate.Length <= 100) { return candidate; }
        }

        return Path.Combine(Path.GetPathRoot(primary) ?? Path.GetTempPath(), fileName);
    }

    public static string WorkdirOf(IDistributedApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return Path.Combine(Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "..", "..")), ".intochat-os");
    }

    public static string[] ResolveKernelInstances(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var children = configuration.GetSection(KernelReplicasKey).GetChildren()
            .Select(static c => c.Value?.Trim().ToLowerInvariant())
            .Where(static v => !string.IsNullOrWhiteSpace(v))
            .Select(static v => v!)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (children.Length > 0) { return children; }

        return ResolveRawKernelInstances(configuration[KernelReplicasKey]?.Trim(), configuration);
    }

    private static string[] ResolveRawKernelInstances(string? raw, IConfiguration configuration)
    {
        if (!string.IsNullOrWhiteSpace(raw))
        {
            if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var replicaCount) && replicaCount >= 1)
            {
                return [.. Enumerable.Range(0, Math.Min(replicaCount, 26)).Select(static i => ((char)('a' + i)).ToString())];
            }

            var parsed = raw.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(static s => s.ToLowerInvariant()).Distinct(StringComparer.Ordinal).ToArray();
            if (parsed.Length > 0) { return parsed; }
        }

        return IntoChatOSNames.IsSovereignTopology(configuration[IntoChatOSNames.TopologyKey]) ? SovereignClusterInstances : Instances;
    }

    public static IResourceBuilder<T> OnDynamicPorts<T>(IResourceBuilder<T> instance, string? env = null) where T : IResourceWithEndpoints
    {
        ArgumentNullException.ThrowIfNull(instance);
        if (!instance.Resource.Annotations.OfType<EndpointAnnotation>().Any(static endpoint => endpoint.Name == "http"))
        {
            _ = instance.WithHttpEndpoint(name: "http", env: env);
        }

        foreach (var endpoint in instance.Resource.Annotations.OfType<EndpointAnnotation>())
        {
            endpoint.Port = null;
            endpoint.IsProxied = true;
        }

        return instance;
    }

    public static IResourceBuilder<YarpResource> AddFront(IDistributedApplicationBuilder builder, string frontName, string role, int port, IEnumerable<EndpointReference> instances)
    {
        ArgumentNullException.ThrowIfNull(builder);
        EndpointReference[] endpoints = [.. instances];
        var allInstances = endpoints.Any(endpoint => endpoint.Resource.Name == role) ? $"{role}-all" : role;
        var front = builder.AddYarp(frontName).WithHostPort(port).WithConfiguration(yarp => ConfigureFrontRoutes(yarp, allInstances, endpoints));
        WireFrontDependencies(builder, front, endpoints);
        ConfigureClusterTimings(front, endpoints.Select(static e => e.Resource.Name).Prepend(allInstances));
        return front;
    }

    public static string InstancePath(string instance) => $"/_instances/{instance}{HostProbePaths.Ready}";

    private static void ConfigureFrontRoutes(IYarpConfigurationBuilder yarp, string allInstances, EndpointReference[] endpoints)
    {
        var all = Probed(yarp.AddCluster(allInstances, [.. endpoints.Cast<object>()]));
        _ = yarp.AddRoute("/{**catch-all}", all).WithTransformUseOriginalHostHeader();
        _ = yarp.AddRoute(HostProbePaths.Ready, all).WithTransformPathSet(HostProbePaths.Alive);
        foreach (var endpoint in endpoints)
        {
            _ = yarp.AddRoute(InstancePath(endpoint.Resource.Name), Probed(yarp.AddCluster(endpoint.Resource.Name, endpoint), HealthyOnly))
                .WithTransformPathSet(HostProbePaths.Alive);
        }
    }

    private static void WireFrontDependencies(IDistributedApplicationBuilder builder, IResourceBuilder<YarpResource> front, EndpointReference[] endpoints)
    {
        foreach (var endpoint in endpoints)
        {
            var instance = builder.CreateResourceBuilder(endpoint.Resource);
            _ = front.WithReference(endpoint).WaitForStart(instance);
            if (endpoint.Resource is IResourceWithEnvironment envRes)
            {
                _ = builder.CreateResourceBuilder(envRes).WithEnvironment(DrainDelayVariable, DrainDelay.ToString("c"));
            }
        }
    }

    private static void ConfigureClusterTimings(IResourceBuilder<YarpResource> front, IEnumerable<string> clusterNames)
    {
        foreach (var cluster in clusterNames)
        {
            var clusterPrefix = $"REVERSEPROXY__CLUSTERS__cluster_{cluster}__";
            var health = clusterPrefix + "HEALTHCHECK__";
            _ = front.WithEnvironment(health + "ACTIVE__INTERVAL", ProbeInterval.ToString("c"))
                .WithEnvironment(health + "ACTIVE__TIMEOUT", ProbeTimeout.ToString("c"))
                .WithEnvironment(health + "PASSIVE__REACTIVATIONPERIOD", Reactivation.ToString("c"))
                .WithEnvironment(clusterPrefix + "HTTPREQUEST__ACTIVITYTIMEOUT", FrontActivityTimeout.ToString("c"));
        }
    }

    private static AspireSdk.Hosting.Yarp.YarpCluster Probed(AspireSdk.Hosting.Yarp.YarpCluster cluster, string? available = null)
        => cluster.WithHealthCheckConfig(new Yarp.ReverseProxy.Configuration.HealthCheckConfig
        {
            AvailableDestinationsPolicy = available,
            Active = new Yarp.ReverseProxy.Configuration.ActiveHealthCheckConfig { Enabled = true, Path = HealthPath },
            Passive = new Yarp.ReverseProxy.Configuration.PassiveHealthCheckConfig { Enabled = true },
        });

    private sealed class WorkdirProjection(string path) : ISoftwareResourceProjection
    {
        public void Apply<TResource>(IResourceBuilder<TResource> builder) where TResource : IResourceWithEnvironment, IResourceWithEndpoints
            => _ = builder.WithEnvironment(SoftwareConfiguration.EnvironmentName(AspireModule.Integration.Key("Workdir")), path);
    }

    private sealed class VariableProjection(string key, string value) : ISoftwareResourceProjection
    {
        public void Apply<TResource>(IResourceBuilder<TResource> builder) where TResource : IResourceWithEnvironment, IResourceWithEndpoints
            => _ = builder.WithEnvironment(key, value);
    }
}
