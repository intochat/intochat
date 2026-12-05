using System.Net.Sockets;
using IntoChat.OS.Aspire.Hosting;
using IntoChat.OS.Modules.AI.Models;

namespace IntoChat.OS.AppHost;

/// <summary>
/// Predefined deployment profiles and Aspire resource helpers for IntoChat.OS AppHost.
/// Provider credentials (e.g. OpenAI API key) and runtimes (e.g. Ollama) are auto-provisioned from the active <see cref="AIProfile"/>.
/// </summary>
internal static class AppHostProfiles
{
    public static IntoChatOSBuilder AddIntoChatOS(
        this IDistributedApplicationBuilder builder,
        string name,
        AIProfile profile,
        IntoChatOSHostingOptions? hosting = null) =>
        OperatingSystemHosting.AddIntoChatOS(builder, name, hosting)
            .UseProfile(profile);

    public static IntoChatOSBuilder UseLocalProfile(this IntoChatOSBuilder os) => os.UseProfile(AIProfile.Local);

    public static IntoChatOSBuilder UseCloudProfile(this IntoChatOSBuilder os) => os.UseProfile(AIProfile.Cloud);

    public static IntoChatOSBuilder UseHybridProfile(this IntoChatOSBuilder os) => os.UseProfile(AIProfile.Hybrid);

    public static IntoChatOSBuilder UseProfile(this IntoChatOSBuilder os, AIProfile profile) => os
        .WithAI(ai => ai
            .Profile(profile)
            .Web(w => w.MicrosoftLearn().Brave().SearXng()))
        .WithInfrastructure(infra => infra
            .Postgres(ResourceBacking.Off)
            .ClickHouse(ResourceBacking.Off)
            .Playwright(ResourceBacking.Off)
            .ArtCraft(ResourceBacking.ExplicitStart)
            .Sandbox(ResourceBacking.LocalContainer));

    public static IntoChatOSBuilder WithVectorDb(this IntoChatOSBuilder os)
    {
        var qdrant = os.ApplicationBuilder.AddQdrant();
        os.RequireHealthyBeforeStart(qdrant.Resource);
        os.AddProjection(new QdrantHostingProjection(qdrant));
        return os;
    }

    public static IntoChatOSBuilder WithLiveKit(this IntoChatOSBuilder os)
    {
        var livekit = os.ApplicationBuilder.AddLiveKit();
        os.RequireHealthyBeforeStart(livekit.Resource);
        os.AddProjection(new LiveKitHostingProjection(livekit));
        return os;
    }

    public static IResourceBuilder<ContainerResource> WithLiveKitWorker(
        this IDistributedApplicationBuilder builder,
        IResourceBuilder<IResourceWithEndpoints> kernel)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(kernel);

        var livekitResource = builder.Resources
            .OfType<ContainerResource>()
            .FirstOrDefault(r => string.Equals(r.Name, "livekit", StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException("LiveKit must be registered via WithLiveKit() before calling WithLiveKitWorker().");
        var livekit = builder.CreateResourceBuilder(livekitResource);
        var openAiApiKey = builder.AddOptionalParameter("openai-api-key", secret: true);
        var configuredParamKey = builder.Configuration["Parameters:openai-api-key"];
        var fallbackOpenAiKey = string.IsNullOrWhiteSpace(configuredParamKey)
            ? builder.Configuration["OpenAI:ApiKey"]
                ?? builder.Configuration["OPENAI_API_KEY"]
                ?? Environment.GetEnvironmentVariable("OPENAI_API_KEY")
            : null;
        var workerContext = Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "..", "Modules", "AI", "Calls", "Worker"));

        var worker = builder.AddDockerfile("ino-voice", workerContext)
            .WithEnvironment("LIVEKIT_URL", ReferenceExpression.Create($"ws://{livekit.GetEndpoint("ws").Property(EndpointProperty.HostAndPort)}"))
            .WithEnvironment("LIVEKIT_API_KEY", "devkey")
            .WithEnvironment("LIVEKIT_API_SECRET", "secret")
            .WithEnvironment("INTOCHAT_KERNEL_URL", kernel.GetEndpoint("http"))
            .WithEnvironment("INTOCHAT_CALL_WORKER_KEY", "dev-call-worker-key")
            .WaitFor(livekit)
            .WaitFor(kernel);

        if (!string.IsNullOrWhiteSpace(configuredParamKey))
        {
            worker = worker.WithEnvironment("OPENAI_API_KEY", openAiApiKey);
        }
        else if (!string.IsNullOrWhiteSpace(fallbackOpenAiKey))
        {
            worker = worker.WithEnvironment("OPENAI_API_KEY", fallbackOpenAiKey.Trim());
        }

        return worker;
    }

    private sealed class QdrantHostingProjection(IResourceBuilder<ContainerResource> qdrant) : IntoChatOSModuleProjection
    {
        public override void Apply<TResource>(IResourceBuilder<TResource> builder)
            => builder.WithEnvironment("Qdrant__Endpoint", qdrant.GetEndpoint("http"));
    }

    private sealed class LiveKitHostingProjection(IResourceBuilder<ContainerResource> livekit) : IntoChatOSModuleProjection
    {
        public override void Apply<TResource>(IResourceBuilder<TResource> builder)
            => builder
                .WithEnvironment("LiveKit__ServerUrl", "ws://localhost:7880")
                .WithEnvironment("LiveKit__InternalUrl", livekit.GetEndpoint("ws"))
                .WithEnvironment("LiveKit__ApiKey", "devkey")
                .WithEnvironment("LiveKit__ApiSecret", "secret")
                .WithEnvironment("LiveKit__WorkerKey", "dev-call-worker-key");
    }

    public static IResourceBuilder<ContainerResource> AddQdrant(this IDistributedApplicationBuilder builder) =>
        builder.AddContainer("qdrant", "qdrant/qdrant", "latest")
            .WithHttpEndpoint(port: 6333, targetPort: 6333, name: "http")
            .WithEndpoint(port: 6334, targetPort: 6334, name: "grpc")
            .WithVolume("intochat-qdrant-data", "/qdrant/storage")
            .WithUrlForEndpoint("http", u =>
            {
                u.DisplayText = "Qdrant Dashboard UI";
                u.Url = "/dashboard";
            });

    public static IResourceBuilder<ContainerResource> AddLiveKit(this IDistributedApplicationBuilder builder) =>
        builder.AddContainer("livekit", "livekit/livekit-server", "latest")
            .WithArgs("--dev", "--bind", "0.0.0.0")
            .WithEnvironment("LIVEKIT_CONFIG", """
                port: 7880
                rtc:
                  tcp_port: 7881
                  udp_port: 7882
                  use_external_ip: false
                  enable_loopback_candidate: true
                keys:
                  devkey: secret
                """)
            .WithHttpEndpoint(port: 7880, targetPort: 7880, name: "ws")
            .WithEndpoint(port: 7881, targetPort: 7881, isProxied: false, name: "rtc-tcp")
            .WithEndpoint(port: 7882, targetPort: 7882, protocol: ProtocolType.Udp, isProxied: false, name: "rtc-udp");
}
