using IntoChat.Sdk.Data;
using IntoChat.Sdk.Settings;

namespace RelateDb.Software.Relate.Internal;

internal sealed class RelateDataSourceContributor : IDataSourceContributor
{
    public ValueTask<DataSourceDescriptor> DescribeAsync(CancellationToken ct = default)
        => ValueTask.FromResult(new DataSourceDescriptor(
            Id: "relatedb",
            DisplayName: "RelateDB Graph",
            BrandAsset: "assets/icons/brands/relatedb.png",
            Kind: DataEngineKind.Graph,
            ConnectionSummary: "relatedb://embedded/cypher25",
            IsHealthy: true));
}

internal sealed class RelateSettingsContributor : ISettingsContributor
{
    public SettingsSchema DescribeSettings() => new(
        Owner: RelateSoftware.PackageId,
        SectionTitle: "RelateDB Property Graph",
        Icon: "database",
        Fields:
        [
            new SettingField("MaxRowsPerQuery", "Max Rows Per Cypher Query", "number", "Upper bound on rows returned by read-only Cypher 25 queries."),
        ],
        Section: SettingsSectionId.Connections);
}
