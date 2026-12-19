using IntoChat.OS.Host.Configuration;
using Microsoft.Extensions.Configuration;

namespace IntoChat.OS.Aspire.Hosting;

public sealed record IntoChatOSHostingOptions
{
    public const string ServiceIdKey = "Orleans:ServiceId";
    public const string ClusterIdKey = "Orleans:ClusterId";
    public const string GrainStateContainerKey = IntoChatOSNames.GrainStateContainerKey;
    public const string LocalModelKey = IntoChatOSNames.LocalModelKey;
    public const string EnvironmentKey = "IntoChatOS:Hosting:Environment";

    public string? ServiceId { get; init; }
    public string? ClusterId { get; init; }
    public string? GrainStateContainer { get; init; }
    public string? DataVolume { get; init; }
    public string? Environment { get; init; }

    public static IntoChatOSHostingOptions Named(IConfiguration configuration, string defaultIdentity)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentException.ThrowIfNullOrWhiteSpace(defaultIdentity);
        return new()
        {
            ServiceId = configuration[ServiceIdKey] ?? defaultIdentity,
            ClusterId = configuration[ClusterIdKey],
            GrainStateContainer = configuration[IntoChatOSNames.GrainStateContainerKey] ?? IntoChatOSNames.GrainStateContainer,
        };
    }
}
