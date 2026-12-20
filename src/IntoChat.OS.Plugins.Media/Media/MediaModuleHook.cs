using DigitalBrain.Capabilities.Http;
using DigitalBrain.Components;
using DigitalBrain.Modules;
using IntoChat.OS.Modules.AI.Attachments;
using IntoChat.OS.Modules.AI.Calls.Application;
using IntoChat.OS.Modules.AI.Calls.Domain;
using IntoChat.OS.Modules.AI.Calls.Infrastructure;
using IntoChat.OS.Modules.AI.Connections;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Voice;
using IntoChat.OS.Modules.Devices.Runtimes.SherpaOnnx;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.OS.Modules.AI.Media;

[Module(ManifestName)]
public sealed class MediaModuleHook : DigitalBrain.Modules.Module
{
    internal const string ManifestName = "ai-media";
    internal const string GeminiHttpClientName = "ai.media.gemini";

    public static ModuleManifest Manifest { get; } = new(
        Provides: [],
        Requires: [],
        Needs: [],
        Settings: [],
        Secrets: []);

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddEgressClient(GeminiHttpClientName, EgressPolicy.Public);
        services.AddEgressClient(LiveKitMediaRoomAdapter.HttpClientName, EgressPolicy.LoopbackAllowed);
        services.TryAddSingleton<ISherpaVoiceEngine, SherpaVoiceEngine>();
        services.TryAddSingleton<IRealtimeClientProvider, RealtimeClientProvider>();
        services.TryAddSingleton<IAudioConverter, OggOpusToWavConverter>();
        services.TryAddSingleton<IPcmAudioDecoder, VoicePcmAudioDecoder>();
        services.TryAddSingleton<IAttachmentVoiceTranscriber, AttachmentVoiceTranscriber>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IAiMediaExtension, AiMediaExtension>());
        ConfigureCallsAndVoiceServices(services);
        services.AddHealthChecks().AddCheck<LiveKitHealthCheck>("livekit", tags: ["ready"]);
    }

    private static void ConfigureCallsAndVoiceServices(IServiceCollection services)
    {
        services.TryAddSingleton<TalkTicketStore>();
        services.TryAddSingleton<IVoiceClients, VoiceClients>();
        services.TryAddSingleton<CallAuthority>(sp => new CallAuthority(sp.GetService<IFriendCheck>(), sp.GetService<TimeProvider>()));
        services.TryAddSingleton<ICallRoomRepository, NeuronCallRoomRepository>();
        services.TryAddSingleton<LiveKitMediaRoomAdapter>();
        services.TryAddSingleton<MeshDirectCallSignalBroker>();
        services.TryAddSingleton<ICallTransport>(static sp => sp.GetRequiredService<LiveKitMediaRoomAdapter>());
        services.TryAddSingleton<IMediaRoomPort>(static sp => sp.GetRequiredService<LiveKitMediaRoomAdapter>());
        services.TryAddSingleton<InoLiveKitSessionHost>();
        services.TryAddSingleton<IInoCallAgentHost>(static sp => sp.GetRequiredService<InoLiveKitSessionHost>());
        services.TryAddSingleton<JoinCallHandler>();
        services.TryAddSingleton<StartCallHandler>();
        services.TryAddSingleton<CallArchiveGateway>();
        services.TryAddSingleton<CallMemoryIndexer>();
        services.TryAddSingleton<CallRecordRecorder>();
        services.TryAddSingleton<CallArchiveSync>();
    }
}
