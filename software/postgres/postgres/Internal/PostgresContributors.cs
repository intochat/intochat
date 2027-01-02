using IntoChat.Sdk.Data;
using IntoChat.Sdk.Settings;

namespace Postgres.Software.Postgres.Internal;

internal sealed class PostgresDataSourceContributor : IDataSourceContributor
{
    public ValueTask<DataSourceDescriptor> DescribeAsync(CancellationToken ct = default)
        => ValueTask.FromResult(new DataSourceDescriptor(
            Id: "postgres",
            DisplayName: "PostgreSQL 18 + pgvector / pgrust",
            BrandAsset: "assets/icons/brands/postgresql.png",
            Kind: DataEngineKind.Sql,
            ConnectionSummary: "postgresql://localhost:5432/intochat",
            IsHealthy: true,
            SqlNeuronType: ISqlDatabase.TypeName));
}

internal sealed class PostgresSettingsContributor : ISettingsContributor
{
    public SettingsSchema DescribeSettings() => new(
        Owner: PostgresSoftware.PackageId,
        SectionTitle: "PostgreSQL 18 + pgvector / pgrust",
        Icon: "database",
        Fields:
        [
            new SettingField("ConnectionString", "Connection String", "string", "PostgreSQL connection URI stored in PIN-Vault.", Secret: true),
        ],
        Section: SettingsSectionId.Connections);
}
