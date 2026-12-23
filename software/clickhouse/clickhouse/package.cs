namespace IntoChat.Software.ClickHouse.ClickHouse;

[SoftwarePackage("clickhouse", "clickhouse", "25.8.0")]
public sealed class ClickHousePackage : ISoftware
{
    public static SoftwareDescriptor Descriptor => new(new SoftwareId("clickhouse", "clickhouse"), "25.8.0")
    {
        Title = "ClickHouse Analytics",
        Description = "Columnar OLAP database and official MCP tools for high-speed data analysis.",
        Isolation = SoftwareIsolation.DevContainer,
        AllowOsNativeFallback = false,
        OciImage = "clickhouse/clickhouse-server:25.8",
        Hosting = new SoftwareHosting(
            ResourceName: "clickhouse",
            Endpoints: [new("http", TargetPort: 8123), new("native", TargetPort: 9000)],
            Volumes: [new("intochat-clickhouse-data", "/var/lib/clickhouse")],
            ExplicitStart: true),
        ProvidesNeuronAliases = ["IClickHouse"],
    };
}
