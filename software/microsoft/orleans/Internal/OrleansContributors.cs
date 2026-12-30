using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Settings;

namespace Microsoft.Software.Orleans.Internal;

internal sealed class OrleansDevStackContributor : IDevStackServiceContributor
{
    public ValueTask<DevStackServiceDescriptor> DescribeServiceAsync(CancellationToken ct = default)
        => ValueTask.FromResult(new DevStackServiceDescriptor(
            Id: "orleans",
            DisplayName: "Microsoft Orleans",
            BrandAsset: "assets/icons/brands/orleans.png",
            StatusSummary: "Healthy · Silo Active (PostgreSQL / pgrust)",
            EndpointUrl: "/orleans/",
            AssistantAccessible: true,
            EmbeddedUiUrl: "/orleans/"));
}

internal sealed class OrleansSettingsContributor : ISettingsContributor
{
    public SettingsSchema DescribeSettings() => new(
        Owner: OrleansSoftware.Descriptor.Id,
        SectionTitle: "Microsoft Orleans Silo",
        Icon: "cpu",
        Fields:
        [
            new SettingField("DashboardEnabled", "Enable Orleans Dashboard", "bool", "Expose Orleans silo dashboard on authenticated loopback."),
        ],
        Section: SettingsSectionId.Apps);
}
