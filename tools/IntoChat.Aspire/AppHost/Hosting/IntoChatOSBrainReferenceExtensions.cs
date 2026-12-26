using Aspire.Hosting.Dotnet;
using IntoChat.Capabilities.Connections;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Orleans;
using IntoChat.Software;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Sdk.Tools;

using Microsoft.Extensions.Configuration;

namespace IntoChat.Aspire.Hosting;

public static partial class IntoChatOSHostingExtensions
{
    public static IResourceBuilder<TResource> WithReference<TResource>(
        this IResourceBuilder<TResource> builder,
        IResourceBuilder<IntoChatOSResource> os)
        where TResource : IResourceWithEnvironment, IResourceWithEndpoints
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(os);
        return builder.WithReference(os.Resource.Composition);
    }

    public static IResourceBuilder<TResource> WithReference<TResource>(this IResourceBuilder<TResource> builder, IntoChatOSBuilder brain)
        where TResource : IResourceWithEnvironment, IResourceWithEndpoints
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(brain);

        ConfigureOrleansReference(builder, brain);
        ConfigureBrainEnvironment(builder, brain);
        WaitUntilHealthy(builder, brain.StartupDependencies);
        foreach (var projection in brain.Projections)
        {
            projection.Apply(builder);
        }

        if (brain.Profile is null || (brain.Profile.UsesDevice && brain.Modules.Contains("intochat/ino", StringComparer.OrdinalIgnoreCase)))
        {
            builder.WithInstallModelCommand(brain);
        }

        return builder;
    }

    private static void ConfigureOrleansReference<TResource>(IResourceBuilder<TResource> builder, IntoChatOSBuilder brain)
        where TResource : IResourceWithEnvironment, IResourceWithEndpoints
    {
        builder.WithAnnotation(new BrainSiloAnnotation(brain));
        builder.WithReference(brain.Orleans);
        builder.WithEnvironment(static context =>
        {
            foreach (var key in context.EnvironmentVariables.Keys.Where(IsOrleansProviderKey).ToArray())
            {
                context.EnvironmentVariables.Remove(key);
            }

            context.EnvironmentVariables.Remove(RuntimeHosting.OrleansGatewayPortVariable);
        });
        foreach (var gateway in builder.Resource.Annotations.OfType<EndpointAnnotation>().Where(static e => e.Name == RuntimeHosting.OrleansGatewayEndpoint).ToArray())
        {
            builder.Resource.Annotations.Remove(gateway);
        }

        if (brain.Clustering is null && builder.Resource is ProjectResource or ExecutableResource or DotnetProjectResource)
        {
            builder.WithEnvironment("Orleans__Endpoints__AdvertisedIPAddress", "127.0.0.1");
            builder.WithEndpoint("orleans-silo", static endpoint => endpoint.IsProxied = false);
        }
    }

    private static void ConfigureBrainEnvironment<TResource>(IResourceBuilder<TResource> builder, IntoChatOSBuilder brain)
        where TResource : IResourceWithEnvironment, IResourceWithEndpoints
    {
        brain.Identity?.Apply(builder);
        if (brain.Environment is { Length: > 0 } environment)
        {
            builder.WithEnvironment("ASPNETCORE_ENVIRONMENT", environment);
            builder.WithEnvironment("DOTNET_ENVIRONMENT", environment);
        }

        foreach (var pair in brain.Settings)
        {
            builder.WithEnvironment(SoftwareConfiguration.EnvironmentName(pair.Key), pair.Value ?? "");
        }

        foreach (var pair in brain.ApplicationBuilder.Configuration.GetSection(IntegrationSchema.SectionName).AsEnumerable())
        {
            if (!string.IsNullOrWhiteSpace(pair.Value) && !pair.Key.Equals(IntegrationSchema.SectionName, StringComparison.OrdinalIgnoreCase))
            {
                builder.WithEnvironment(SoftwareConfiguration.EnvironmentName(pair.Key), pair.Value);
            }
        }

        BindPublicOriginAndOtlp(builder);
    }

    private static void BindPublicOriginAndOtlp<TResource>(IResourceBuilder<TResource> builder)
        where TResource : IResourceWithEnvironment, IResourceWithEndpoints
    {
        builder.WithEnvironment(context =>
        {
            var origin = SoftwareConfiguration.EnvironmentName(ConnectionsConfiguration.PublicOriginKey);
            if (!context.EnvironmentVariables.ContainsKey(origin))
            {
                context.EnvironmentVariables[origin] = builder.GetEndpoint("http");
            }
        });

        var configuration = builder.ApplicationBuilder.Configuration;
        if (builder.ApplicationBuilder.ExecutionContext.IsRunMode
            && string.IsNullOrEmpty(configuration["ASPIRE_DASHBOARD_OTLP_ENDPOINT_URL"])
            && configuration["ASPIRE_DASHBOARD_OTLP_HTTP_ENDPOINT_URL"] is { Length: > 0 } http)
        {
            _ = builder.WithEnvironment("OTEL_EXPORTER_OTLP_ENDPOINT", http);
            _ = builder.WithEnvironment("OTEL_EXPORTER_OTLP_PROTOCOL", "http/protobuf");
        }
    }

    private static bool IsOrleansProviderKey(string key)
        => key.StartsWith("Orleans__Clustering__", StringComparison.Ordinal)
            || key.StartsWith("Orleans__Reminders__", StringComparison.Ordinal)
            || key.StartsWith("Orleans__GrainStorage__", StringComparison.Ordinal)
            || key.StartsWith("Orleans__Streaming__", StringComparison.Ordinal)
            || key.StartsWith("Orleans__GrainDirectory__", StringComparison.Ordinal)
            || key.StartsWith("Orleans__BroadcastChannel__", StringComparison.Ordinal);

    private static void WaitUntilHealthy<TResource>(IResourceBuilder<TResource> builder, IReadOnlyList<IResource> dependencies)
        where TResource : IResourceWithEnvironment, IResourceWithEndpoints
    {
        foreach (var dependency in dependencies)
        {
            builder.WithAnnotation(new WaitAnnotation(dependency, WaitType.WaitUntilHealthy, exitCode: 0));
        }
    }
}
