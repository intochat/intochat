using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;

namespace IntoChat.OS.Aspire.Hosting;

/// <summary>First-class Aspire resource representing a Qdrant vector database container.</summary>
public sealed class QdrantResource(string name) : ContainerResource(name), IResourceWithConnectionString
{
    public const string HttpEndpointName = "http";
    public const string GrpcEndpointName = "grpc";

    public EndpointReference HttpEndpoint => new(this, HttpEndpointName);

    public ReferenceExpression ConnectionStringExpression
        => ReferenceExpression.Create($"Endpoint={HttpEndpoint}");
}

public static class QdrantHostingExtensions
{
    public static IResourceBuilder<QdrantResource> AddQdrant(
        this IDistributedApplicationBuilder builder,
        string name = "qdrant",
        int httpPort = 6333,
        int grpcPort = 6334,
        string volumeName = "intochat-qdrant-data")
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(volumeName);

        var resource = new QdrantResource(name);
        return builder.AddResource(resource)
            .WithImage("qdrant/qdrant", "latest")
            .WithHttpEndpoint(port: httpPort, targetPort: 6333, name: QdrantResource.HttpEndpointName)
            .WithEndpoint(port: grpcPort, targetPort: 6334, name: QdrantResource.GrpcEndpointName)
            .WithVolume(volumeName, "/qdrant/storage")
            .WithHttpHealthCheck("/readyz", endpointName: QdrantResource.HttpEndpointName)
            .WithUrlForEndpoint(QdrantResource.HttpEndpointName, u =>
            {
                u.DisplayText = "Qdrant Dashboard UI";
                u.Url = "/dashboard";
            });
    }

    public static IResourceBuilder<TDestination> WithReference<TDestination>(
        this IResourceBuilder<TDestination> builder,
        IResourceBuilder<QdrantResource> qdrant)
        where TDestination : IResourceWithEnvironment
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(qdrant);

        var appBuilder = builder.ApplicationBuilder;
        var resource = qdrant.Resource;
        return builder.WithEnvironment(context =>
        {
            if (!context.ExecutionContext.IsPublishMode && !appBuilder.Resources.Contains(resource))
            {
                return;
            }

            context.EnvironmentVariables[$"ConnectionStrings__{resource.Name}"] = resource.ConnectionStringExpression;
            context.EnvironmentVariables["Qdrant__Endpoint"] = qdrant.GetEndpoint(QdrantResource.HttpEndpointName);
        });
    }
}
