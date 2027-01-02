using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Settings;

namespace Zaneris.Software.Passenger.Internal;

internal sealed class PassengerDevStackContributor(PassengerBinary binary) : IDevStackServiceContributor
{
    public ValueTask<DevStackServiceDescriptor> DescribeServiceAsync(CancellationToken ct = default)
        => ValueTask.FromResult(new DevStackServiceDescriptor(
            Id: "passenger",
            DisplayName: "Zaneris Passenger IDE",
            BrandAsset: "assets/icons/brands/dotnet.png",
            StatusSummary: binary.FindInstalled() is null
                ? $"{PassengerRelease.Version} · downloads on first use"
                : $"{PassengerRelease.Version} · installed",
            EndpointUrl: "/mcp/passenger",
            AssistantAccessible: true));
}

internal sealed class PassengerSettingsContributor : ISettingsContributor
{
    public SettingsSchema DescribeSettings() => new(
        Owner: PassengerSoftware.PackageId,
        SectionTitle: "Zaneris Passenger IDE",
        Icon: "code-xml",
        Fields:
        [
            new SettingField("DefaultWorkspaceRoot", "Workspace folder", "string", "Full path of the solution folder Passenger works in."),
        ],
        Section: SettingsSectionId.Apps);
}
