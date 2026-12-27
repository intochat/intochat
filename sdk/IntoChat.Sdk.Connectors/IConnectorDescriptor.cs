namespace IntoChat.Sdk.Connectors;

public sealed record ConnectorDescriptor(
    string Id,
    string DisplayName,
    string BrandAsset,
    string Category,
    string Summary,
    bool IsConfigured = false,
    string? DocsUrl = null);

public interface IConnectorDescriptor
{
    ValueTask<ConnectorDescriptor> DescribeConnectorAsync(CancellationToken ct = default);
}

public sealed record DevStackServiceDescriptor(
    string Id,
    string DisplayName,
    string BrandAsset,
    string StatusSummary,
    string EndpointUrl,
    bool AssistantAccessible = true,
    string? EmbeddedUiUrl = null);

public interface IDevStackServiceContributor
{
    ValueTask<DevStackServiceDescriptor> DescribeServiceAsync(CancellationToken ct = default);
}
