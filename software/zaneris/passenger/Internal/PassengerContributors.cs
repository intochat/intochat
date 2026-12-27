using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Settings;

namespace Zaneris.Software.Passenger.Internal;

internal sealed class PassengerDevStackContributor : IDevStackServiceContributor
{
    public ValueTask<DevStackServiceDescriptor> DescribeServiceAsync(CancellationToken ct = default)
        => ValueTask.FromResult(new DevStackServiceDescriptor(
            Id: "passenger",
            DisplayName: "Zaneris Passenger IDE",
            BrandAsset: "assets/icons/brands/dotnet.png",
            StatusSummary: "Healthy · Roslyn Semantic Index Ready",
            EndpointUrl: "mcp://passenger/workspace",
            AssistantAccessible: true,
            EmbeddedUiUrl: "/devtools/passenger"));
}

internal sealed class PassengerSettingsContributor : ISettingsContributor
{
    public SettingsSchema DescribeSettings() => new(
        Owner: PassengerSoftware.PackageId,
        SectionTitle: "Zaneris Passenger IDE",
        Icon: "code-xml",
        Fields:
        [
            new SettingField("WorkspaceRoot", "Indexed Workspace Root", "string", "Primary solution directory for Roslyn symbol search."),
        ],
        Section: SettingsSectionId.Apps);
}
