using IntoChat.Sdk.Data;
using IntoChat.Sdk.Settings;

namespace Qdrant.Software.Qdrant.Internal;

internal sealed class QdrantDataSourceContributor : IDataSourceContributor
{
    public ValueTask<DataSourceDescriptor> DescribeAsync(CancellationToken ct = default)
        => ValueTask.FromResult(new DataSourceDescriptor(
            Id: "qdrant",
            DisplayName: "Qdrant Vector",
            BrandAsset: "assets/icons/brands/qdrant.png",
            Kind: DataEngineKind.Vector,
            ConnectionSummary: "qdrant://localhost:6334/memory_384d (384-D)",
            IsHealthy: true));
}

internal sealed class QdrantSettingsContributor : ISettingsContributor
{
    public SettingsSchema DescribeSettings() => new(
        Owner: QdrantSoftware.PackageId,
        SectionTitle: "Qdrant Vector Index",
        Icon: "database",
        Fields:
        [
            new SettingField("Collection", "Collection Name", "string", "Pointer-only 384-D vector collection with zero raw text payloads."),
        ],
        Section: SettingsSectionId.Connections);
}
