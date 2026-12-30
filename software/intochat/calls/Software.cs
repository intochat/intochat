using IntoChat.Invocation;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Tools.Agents.Tools;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Software.Calls.Contracts;
using IntoChat.Software.Calls.Infrastructure.Voice;
using IntoChat.Sdk.Connectors.Http;
using IntoChat.Sdk.Identity.Http;
using IntoChat.Sdk.Secrets;
using IntoChat.Software.Calls.Application;
using IntoChat.Software.Calls.Infrastructure;
using IntoChat.Software.Calls.Infrastructure.Media;
using IntoChat.Software.Calls.Infrastructure.Wire;
using IntoChat.Software.Calls.Internal;
using IntoChat.Software.Calls.Presentation;
using IntoChat.Sdk.AI.Voice;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Software.Calls;

[SoftwarePackage("intochat", "calls", "1.0.0")]
public sealed class CallsSoftware : ISoftware
{
    public static SoftwareDescriptor Descriptor => new(new SoftwareId("intochat", "calls"), "1.0.0")
    {
        SoftwareType = typeof(CallsSoftware),
        ConfigureServicesAction = ConfigureServices,
        Title = "IntoChat Calls",
        Description = "Audio/video rooms over IntoChat Cloud RTC, P2P Mesh, or optional LiveKit, emitting CallStarted, SpeechTranscribed, and CallEnded signals.",
        Category = SoftwareCategory.App,
        Delivery = SoftwareDeliveryKind.BuiltIn,
        Isolation = SoftwareIsolation.HostTrusted,
        AllowOsNativeFallback = true,
        ContractsAssembly = typeof(ICallRoom).Assembly,
        Hosting = new SoftwareHosting(
            ResourceName: "calls",
            ExplicitStart: true,
            OptionsSection: SoftwareConfiguration.Section("intochat", "calls")),
        NeuronTypes =
        [
            typeof(IntoChat.Software.Calls.Infrastructure.CallRoom),
            typeof(CallArchive),
            typeof(IntoChat.Software.Calls.Infrastructure.CallTranscript),
            typeof(CallsScreen),
        ],
        Requires =
        [
            new SoftwareId("intochat", "chat"),
        ],
    };

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.TryAddSingleton<TalkTicketStore>();
        services.AddEgressClient(LiveKitMediaRoomAdapter.HttpClientName, EgressPolicy.LoopbackAllowed);
        services.AddEgressClient(CloudRtcCallTransport.HttpClientName, EgressPolicy.Public);
        services.AddSoftwareHttpClient<CallsOpenAiAudioHttpClient>(
            new SoftwareId("intochat", "calls"),
            EgressPolicy.FixedHosts("api.openai.com"),
            SecretHeaderBinding.Bearer("provider.openai.api_key"),
            resilience: HttpResilienceProfile.Standard,
            configure: static c => c.BaseAddress = new Uri("https://api.openai.com/v1/"));
        services.TryAddSingleton<IVoiceClients, SdkVoiceClients>();
        services.TryAddSingleton<IntoChat.Software.Calls.Domain.CallAuthority>();
        services.TryAddSingleton<MeshDirectCallSignalBroker>();
        services.TryAddSingleton<MlsSFrameKeyProvider>();
        services.TryAddSingleton<P2pWebRtcCallTransport>();
        services.TryAddSingleton<IMediaRoomPort, LiveKitMediaRoomAdapter>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ICallTransport, CloudRtcCallTransport>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ICallTransport, P2pWebRtcCallTransport>());
        services.TryAddSingleton<CallTransportResolver>();
        services.TryAddSingleton<ICallTransportResolver>(static sp => sp.GetRequiredService<CallTransportResolver>());
        services.TryAddSingleton<ICallTransport>(static sp => sp.GetRequiredService<CallTransportResolver>());
        services.TryAddSingleton<IInoCallAgentHost, InoLiveKitSessionHost>();
        services.TryAddSingleton<CallMemoryIndexer>();
        services.TryAddSingleton<CallArchiveGateway>();
        services.TryAddSingleton<CallRecordRecorder>();
        services.TryAddSingleton<CallArchiveSync>();
        services.TryAddSingleton<StartCallHandler>();
        services.TryAddSingleton<JoinCallHandler>();
        RuntimeProtocol.Register(CallsScreenJsonContext.Default);
        RuntimeProtocol.Register(PluginsMediaJsonContext.Default);
        ScreenPackageRegistry.Register(typeof(CallsScreen), static () => CallsScreen.Bundle);
        ScreenOperationsCatalog.RegisterScreenType(typeof(CallsScreen));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ISettingsContributor, CallsSettingsContributor>());
    }

    public static void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapCallsEndpoints();
        endpoints.MapTalkEndpoint();
        MeshDirectCallSignalBroker.MapEndpoints(endpoints);
    }
}
