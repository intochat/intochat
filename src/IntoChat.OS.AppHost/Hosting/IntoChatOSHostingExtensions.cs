using System.Runtime.CompilerServices;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Azure;
using Aspire.Hosting.Orleans;
using DigitalBrain.Modules.Configuration;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.Extensions.Hosting;

namespace IntoChat.OS.Aspire.Hosting;

public static partial class IntoChatOSHostingExtensions
{
    private const string OrleansResourceSuffix = "intochat-os";

    static IntoChatOSHostingExtensions() => InitializeConfigurationRoot();

    [ModuleInitializer]
    internal static void InitializeConfigurationRoot() => ModuleConfigurationOptions.Current = new() { Root = "IntoChatOS" };

    public static IResourceBuilder<ParameterResource> AddOptionalParameter(this IDistributedApplicationBuilder builder, string name, bool secret = false)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (builder.Resources.OfType<ParameterResource>().FirstOrDefault(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase)) is { } existing)
        {
            return builder.CreateResourceBuilder(existing);
        }

        if (builder.ExecutionContext.IsRunMode
            && !name.StartsWith("Modules-", StringComparison.OrdinalIgnoreCase)
            && string.IsNullOrWhiteSpace(builder.Configuration[$"Parameters:{name}"])
            && builder.Configuration[$"Parameters:Modules-{name}"] is { Length: > 0 } legacyValue)
        {
            builder.Configuration[$"Parameters:{name}"] = legacyValue;
        }

        var parameter = builder.AddParameter(name, secret: secret);
        return builder.ExecutionContext.IsRunMode ? parameter.AsOptional() : parameter;
    }

    public static IntoChatOSBuilder WithOptionalSecret(this IntoChatOSBuilder brain, string parameterName, string environmentVariable)
    {
        ArgumentNullException.ThrowIfNull(brain);
        ArgumentException.ThrowIfNullOrWhiteSpace(parameterName);
        ArgumentException.ThrowIfNullOrWhiteSpace(environmentVariable);
        brain.AddProjection(new OptionalSecretProjection(environmentVariable, brain.ApplicationBuilder.AddOptionalParameter(parameterName, secret: true)));
        return brain;
    }

    public static IResourceBuilder<IntoChatOSResource> WithOptionalSecret(
        this IResourceBuilder<IntoChatOSResource> os,
        string parameterName,
        string environmentVariable)
    {
        ArgumentNullException.ThrowIfNull(os);
        os.Resource.Composition.WithOptionalSecret(parameterName, environmentVariable);
        return os;
    }

    public static IResourceBuilder<AzureBlobStorageContainerResource> AddBlobContainer(this IntoChatOSBuilder brain, string name)
    {
        ArgumentNullException.ThrowIfNull(brain);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return (brain.Storage ?? throw new InvalidOperationException("Blob containers require the orleans module hosted on Azurite (OrleansModuleHosting with WithAzurite)."))
            .AddBlobContainer(brain.ResourceName(name), blobContainerName: name);
    }

    public static IntoChatOSBuilder AddIntoChatOSBrain(this IDistributedApplicationBuilder builder, string name, IntoChatOSHostingOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        options ??= new();
        var serviceId = options.ServiceId ?? builder.Configuration[IntoChatOSHostingOptions.ServiceIdKey] ?? name;
        ArgumentException.ThrowIfNullOrWhiteSpace(serviceId);
        var clusterId = options.ClusterId ?? builder.Configuration[IntoChatOSHostingOptions.ClusterIdKey]
            ?? (builder.Environment.IsDevelopment() ? $"os-{Guid.NewGuid():N}" : serviceId);
        ArgumentException.ThrowIfNullOrWhiteSpace(clusterId);

        var showsShortNames = !builder.Resources.OfType<IntoChatOSResource>().Any();
        var resource = CreateOsResource(builder, name, showsShortNames);
        var orleans = builder.AddOrleans($"{name}-{OrleansResourceSuffix}").WithClusterId(clusterId).WithServiceId(serviceId).WithDevelopmentClustering();
        var brain = CreateBrain(builder, name, resource, orleans, showsShortNames, serviceId, clusterId, options);
        resource.Resource.Composition = brain;
        brain.AddProjection(MasterKey.Provision(builder, name));
        if (AuthPosture.Provision(builder) is { } posture)
        {
            brain.AddProjection(posture);
        }

        return brain;
    }

    private static IntoChatOSBuilder CreateBrain(
        IDistributedApplicationBuilder builder,
        string name,
        IResourceBuilder<IntoChatOSResource> resource,
        OrleansService orleans,
        bool showsShortNames,
        string serviceId,
        string clusterId,
        IntoChatOSHostingOptions options)
        => new(builder, name, resource, orleans)
        {
            ShowsShortNames = showsShortNames,
            ServiceId = serviceId,
            ClusterId = clusterId,
            GrainStateContainer = options.GrainStateContainer ?? builder.Configuration[IntoChatOSHostingOptions.GrainStateContainerKey] ?? IntoChatOSNames.GrainStateContainer,
            Environment = builder.Configuration[IntoChatOSHostingOptions.EnvironmentKey] is { Length: > 0 } configured ? configured : options.Environment,
        };

    public static IDistributedApplicationBuilder RemoveResources<TResource>(this IDistributedApplicationBuilder builder)
        where TResource : IResource
    {
        ArgumentNullException.ThrowIfNull(builder);
        var toRemove = builder.Resources.OfType<TResource>().Cast<IResource>().ToHashSet();
        if (toRemove.Count == 0)
        {
            return builder;
        }

        foreach (var resource in toRemove)
        {
            _ = builder.Resources.Remove(resource);
        }

        foreach (var remaining in builder.Resources)
        {
            var stale = remaining.Annotations.Where(a =>
                (a is WaitAnnotation wait && toRemove.Contains(wait.Resource))
                || (a is ResourceRelationshipAnnotation rel && toRemove.Contains(rel.Resource))).ToArray();
            foreach (var item in stale)
            {
                _ = remaining.Annotations.Remove(item);
            }
        }

        return builder;
    }

    public static IResourceBuilder<ContainerResource> AddIntoChatOSContainer(
        this IDistributedApplicationBuilder builder,
        string name,
        string image = "ghcr.io/intochat/os",
        string tag = "latest",
        int? httpPort = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(image);
        ArgumentException.ThrowIfNullOrWhiteSpace(tag);
        return builder.AddContainer(name, image, tag)
            .WithHttpEndpoint(port: httpPort, targetPort: IntoChatOSNames.ContainerHttpPort, name: "http")
            .WithHttpHealthCheck("/health", endpointName: "http");
    }

    public static IResourceBuilder<ContainerResource> WithBootstrapOwner(
        this IResourceBuilder<ContainerResource> builder,
        string username,
        string password)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(username);
        ArgumentException.ThrowIfNullOrWhiteSpace(password);
        return builder
            .WithEnvironment(ModuleConfiguration.EnvironmentName(AuthKeys.Username), username)
            .WithEnvironment(ModuleConfiguration.EnvironmentName(AuthKeys.Password), password);
    }

    public static IResourceBuilder<ContainerResource> WithTopology(
        this IResourceBuilder<ContainerResource> builder,
        string topology)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(topology);
        return builder.WithEnvironment(ModuleConfiguration.EnvironmentName(IntoChatOSNames.TopologyKey), topology);
    }

    private static IResourceBuilder<IntoChatOSResource> CreateOsResource(IDistributedApplicationBuilder builder, string name, bool showsShortNames)
        => builder.AddResource(new IntoChatOSResource(showsShortNames ? ResourceNames.RootFor(builder, name) : name))
            .ExcludeFromManifest()
            .WithIconName(ResourceNames.RootIcon)
            .WithInitialState(new CustomResourceSnapshot
            {
                ResourceType = "IntoChat",
                CreationTimeStamp = DateTime.UtcNow,
                State = KnownResourceStates.Running,
                Properties = [new(CustomResourceKnownProperties.Source, "IntoChat components")],
            })
            .WithGovernedCommand("reset-state", "Reset Local State", CommandAudience.PersonOnly, async _ =>
            {
                var code = await LocalReset.RunFromAppHostAsync(builder, ["--yes"]);
                return code == 0 ? CommandResults.Success() : CommandResults.Failure("Local reset failed.");
            });

    private sealed class OptionalSecretProjection(string variable, IResourceBuilder<ParameterResource> parameter) : IntoChatOSModuleProjection
    {
        public override void Apply<TResource>(IResourceBuilder<TResource> builder)
            => builder.WithEnvironment(variable, parameter);
    }
}
