using System.Net.Sockets;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;

namespace IntoChat.OS.Aspire.Hosting;

/// <summary>First-class Aspire resource representing a LiveKit SFU server container.</summary>
public sealed class LiveKitResource(
    string name,
    string apiKey = LiveKitResource.DefaultApiKey,
    string apiSecret = LiveKitResource.DefaultApiSecret,
    int wsPort = 7880) : ContainerResource(name), IResourceWithConnectionString
{
    public const string WsEndpointName = "ws";
    public const string RtcTcpEndpointName = "rtc-tcp";
    public const string RtcUdpEndpointName = "rtc-udp";
    public const string DefaultApiKey = "devkey";
    public const string DefaultApiSecret = "secret";

    public string ApiKey { get; } = apiKey;

    public string ApiSecret { get; } = apiSecret;

    public int WsPort { get; } = wsPort;

    public string PublicUrl => $"ws://localhost:{WsPort}";

    public EndpointReference WsEndpoint => new(this, WsEndpointName);

    public ReferenceExpression ConnectionStringExpression
        => ReferenceExpression.Create($"Endpoint={WsEndpoint};ApiKey={ApiKey};ApiSecret={ApiSecret}");
}

public static class LiveKitHostingExtensions
{
    public static IResourceBuilder<LiveKitResource> AddLiveKit(
        this IDistributedApplicationBuilder builder,
        string name = "livekit",
        int wsPort = 7880,
        int rtcTcpPort = 7881,
        int rtcUdpPort = 7882,
        string apiKey = LiveKitResource.DefaultApiKey,
        string apiSecret = LiveKitResource.DefaultApiSecret)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(apiKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(apiSecret);

        var resource = new LiveKitResource(name, apiKey, apiSecret, wsPort);
        return builder.AddResource(resource)
            .WithImage("livekit/livekit-server", "latest")
            .WithArgs("--dev", "--bind", "0.0.0.0")
            .WithEnvironment("LIVEKIT_CONFIG", $"""
                port: 7880
                rtc:
                  tcp_port: 7881
                  udp_port: 7882
                  use_external_ip: false
                  enable_loopback_candidate: true
                keys:
                  {apiKey}: {apiSecret}
                """)
            .WithHttpEndpoint(port: wsPort, targetPort: 7880, name: LiveKitResource.WsEndpointName)
            .WithEndpoint(port: rtcTcpPort, targetPort: 7881, isProxied: false, name: LiveKitResource.RtcTcpEndpointName)
            .WithEndpoint(port: rtcUdpPort, targetPort: 7882, protocol: ProtocolType.Udp, isProxied: false, name: LiveKitResource.RtcUdpEndpointName);
    }

    public static IResourceBuilder<TDestination> WithReference<TDestination>(
        this IResourceBuilder<TDestination> builder,
        IResourceBuilder<LiveKitResource> livekit)
        where TDestination : IResourceWithEnvironment
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(livekit);

        var appBuilder = builder.ApplicationBuilder;
        var resource = livekit.Resource;
        return builder.WithEnvironment(context =>
        {
            if (!context.ExecutionContext.IsPublishMode && !appBuilder.Resources.Contains(resource))
            {
                return;
            }

            context.EnvironmentVariables[$"ConnectionStrings__{resource.Name}"] = resource.ConnectionStringExpression;
            context.EnvironmentVariables["LiveKit__ServerUrl"] = resource.PublicUrl;
            context.EnvironmentVariables["LiveKit__InternalUrl"] = livekit.GetEndpoint(LiveKitResource.WsEndpointName);
            context.EnvironmentVariables["LiveKit__ApiKey"] = resource.ApiKey;
            context.EnvironmentVariables["LiveKit__ApiSecret"] = resource.ApiSecret;
            context.EnvironmentVariables["RUST_LOG"] = "error,libwebrtc=off";
        });
    }
}
