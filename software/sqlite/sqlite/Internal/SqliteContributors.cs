using IntoChat.Sdk.Data;
using IntoChat.Sdk.Settings;

namespace Sqlite.Software.Sqlite.Internal;

internal sealed class SqliteDataSourceContributor : IDataSourceContributor
{
    public ValueTask<DataSourceDescriptor> DescribeAsync(CancellationToken ct = default)
        => ValueTask.FromResult(new DataSourceDescriptor(
            Id: "sqlite",
            DisplayName: "SQLite WAL",
            BrandAsset: "assets/icons/brands/sqlite.png",
            Kind: DataEngineKind.Sql,
            ConnectionSummary: "sqlite://local/orleans.db (WAL)",
            IsHealthy: true,
            SqlNeuronType: SqliteDatabase.TypeName));
}

internal sealed class SqliteSettingsContributor : ISettingsContributor
{
    public SettingsSchema DescribeSettings() => new(
        Owner: SqliteSoftware.PackageId,
        SectionTitle: "SQLite Sovereign Storage",
        Icon: "database",
        Fields:
        [
            new SettingField("JournalMode", "Journal Mode", "string", "WAL journal mode for zero-Docker local durability."),
        ],
        Section: SettingsSectionId.Connections);
}
