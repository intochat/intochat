using System.Diagnostics.CodeAnalysis;
using DigitalBrain.Modules;
using System.Reflection;

namespace DigitalBrain.Capabilities.Connections.Connectors;

public sealed record ConnectorDefinition(
    string Id,
    string DisplayName,
    string[] AuthMethods,
    string[] RequiredIntegrations)
{
    public string ExternalSystem { get; init; } = DisplayName;
    public string[] OptionalIntegrations { get; init; } = [];
    public Type[] Neurons { get; init; } = [];
    public Type[] Signals { get; init; } = [];
    public OAuthMethod[] OAuthMethods { get; init; } = [];
    public OAuthDeviceMethod[] DeviceMethods { get; init; } = [];

    public bool IsToolServer { get; init; }


    public void Validate()
    {
        var required = RequiredIntegrations ?? [];
        var optional = OptionalIntegrations ?? [];
        foreach (var method in OAuthMethods ?? []) { RequireDeclaredIntegration("OAuthMethod", method.Id, method.IntegrationId, required, optional); }
        foreach (var method in DeviceMethods ?? [])
        {
            if (string.IsNullOrWhiteSpace(method.DeviceAuthorizationEndpoint) || string.IsNullOrWhiteSpace(method.TokenEndpoint))
            {
                throw new InvalidOperationException($"OAuthDeviceMethod '{method.Id}' on connector '{Id}' must declare both DeviceAuthorizationEndpoint and TokenEndpoint.");
            }
            if (string.IsNullOrWhiteSpace(method.DefaultClientId) && string.IsNullOrWhiteSpace(method.IntegrationId))
            {
                throw new InvalidOperationException($"OAuthDeviceMethod '{method.Id}' on connector '{Id}' must declare either DefaultClientId or IntegrationId.");
            }
            if (!string.IsNullOrWhiteSpace(method.IntegrationId)) { RequireDeclaredIntegration("OAuthDeviceMethod", method.Id, method.IntegrationId, required, optional); }
        }
    }

    private void RequireDeclaredIntegration(string kind, string methodId, string integrationId, string[] required, string[] optional)
    {
        if (string.IsNullOrWhiteSpace(integrationId) || (!required.Contains(integrationId, StringComparer.Ordinal) && !optional.Contains(integrationId, StringComparer.Ordinal)))
        {
            throw new InvalidOperationException($"{kind} '{methodId}' on connector '{Id}' references integration '{integrationId}', which is not declared in RequiredIntegrations or OptionalIntegrations.");
        }
    }

    private static readonly string[] MemberNames = ["Connector", "Connectors"];

    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Module types and static connector properties/fields are preserved at compile time by AotPreservationGenerator.")]
    public static ConnectorDefinition[] DeclaredBy([DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicFields)] Type module)
    {
        ArgumentNullException.ThrowIfNull(module);
        const BindingFlags flags = BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly;
        return MemberNames.SelectMany(name =>
            (module.GetProperty(name, flags)?.GetValue(null) ?? module.GetField(name, flags)?.GetValue(null)) switch
            {
                ConnectorDefinition one => [one],
                IEnumerable<ConnectorDefinition> many => many,
                _ => [],
            }).ToArray();
    }
}
