using ClickHouse.Software.ClickHouse.Contracts;
using IntoChat.Sdk.Data;
using IntoChat.Sdk.Settings;

namespace ClickHouse.Software.ClickHouse.Internal;

internal sealed class ClickHouseDataSourceContributor : IDataSourceContributor
{
    public ValueTask<DataSourceDescriptor> DescribeAsync(CancellationToken ct = default)
        => ValueTask.FromResult(new DataSourceDescriptor(
            Id: "clickhouse",
            DisplayName: "ClickHouse OLAP",
            BrandAsset: "assets/icons/brands/clickhouse.png",
            Kind: DataEngineKind.TimeSeries,
            ConnectionSummary: "http://localhost:8123 (Analytical)",
            IsHealthy: true,
            SqlNeuronType: IClickHouseDatabase.TypeName));
}

internal sealed class ClickHouseSettingsContributor : ISettingsContributor
{
    public SettingsSchema DescribeSettings() => new(
        Owner: ClickHouseSoftware.PackageId,
        SectionTitle: "ClickHouse OLAP",
        Icon: "database",
        Fields:
        [
            new SettingField("Endpoint", "HTTP Endpoint", "string", "ClickHouse HTTP interface URL."),
        ],
        Section: SettingsSectionId.Connections,
        SecretSlots:
        [
            new SecretSlotRequest("connector.clickhouse.key", "ClickHouse HTTP Key", "Authenticated ClickHouse API key.", ProviderHint: "clickhouse", Required: false),
        ]);
}
