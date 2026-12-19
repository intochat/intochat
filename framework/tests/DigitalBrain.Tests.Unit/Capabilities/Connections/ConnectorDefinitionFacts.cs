using DigitalBrain.Capabilities.Connections.Connectors;

namespace DigitalBrain.Capabilities.Connections.Tests.Unit;

public sealed class ConnectorDefinitionFacts
{
    private sealed class SampleModule
    {
        public static ConnectorDefinition[] Connectors { get; } =
        [
            new ConnectorDefinition("gmail", "Gmail", ["google"], ["google-oauth"])
        ];
    }

    [Fact]
    public void DeclaredByReadsAStaticConnectorsProperty()
    {
        var connectors = ConnectorDefinition.DeclaredBy(typeof(SampleModule));
        var connector = Assert.Single(connectors);
        Assert.Equal("gmail", connector.Id);
    }

    [Fact]
    public void OAuthMethodMustNameADeclaredIntegration()
    {
        var undeclared = new ConnectorDefinition("gmail", "Gmail", ["google"], [])
        {
            OAuthMethods = [new OAuthMethod("google", "https://accounts.google.com/o/oauth2/v2/auth", "https://oauth2.googleapis.com/token", ["openid"], "google-oauth")]
        };

        var ex = Assert.Throws<InvalidOperationException>(() => undeclared.Validate());
        Assert.Contains("google-oauth", ex.Message, StringComparison.Ordinal);

        (undeclared with { RequiredIntegrations = ["google-oauth"] }).Validate();
        (undeclared with { OptionalIntegrations = ["google-oauth"] }).Validate();
    }

    [Fact]
    public void OAuthDeviceMethodValidatesEndpointsClientIdAndOptionalIntegration()
    {
        var publicDevice = CreateDeviceConnector("forge", DefaultClientId: "public-desktop-client");
        publicDevice.Validate();

        Assert.Throws<InvalidOperationException>(() => CreateDeviceConnector("forge").Validate());

        var undeclared = CreateDeviceConnector("forge", DefaultClientId: "public-desktop-client", IntegrationId: "forge-oauth");
        Assert.Throws<InvalidOperationException>(() => undeclared.Validate());

        (undeclared with { OptionalIntegrations = ["forge-oauth"] }).Validate();
    }

    private static ConnectorDefinition CreateDeviceConnector(string id, string? DefaultClientId = null, string? IntegrationId = null)
        => new(id, "Forge", ["device"], [])
        {
            DeviceMethods =
            [
                new OAuthDeviceMethod(
                    "device",
                    "https://forge.example.test/login/device/code",
                    "https://forge.example.test/login/oauth/access_token",
                    ["repo"],
                    DefaultClientId: DefaultClientId,
                    IntegrationId: IntegrationId)
            ]
        };
}
