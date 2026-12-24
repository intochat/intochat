using IntoChat.Sdk.Wire;
using IntoChat.Software;

namespace IntoChat.Software.Sqlite;

[SoftwarePackage("sqlite", "sqlite", "3.49.0")]
public sealed class SqliteSoftware : ISoftware
{
    public static readonly SoftwareId SoftwareId = new("sqlite", "sqlite");

    public static SoftwareDescriptor Descriptor { get; } = new(SoftwareId, "3.49.0")
    {
        Title = "SQLite Local State Engine",
        Description = "Zero-daemon embedded WAL grain and relational storage engine for instant local desktop and appliance boot.",
        Category = SoftwareCategory.Storage,
        Delivery = SoftwareDeliveryKind.BuiltIn,
        Isolation = SoftwareIsolation.HostTrusted,
        ProvidedCapabilities = ["storage.state", "storage.sql"],
    };
}
