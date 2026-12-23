using IntoChat.Capabilities.Http;
using IntoChat.Components;
using IntoChat.Modules.AI.Attachments;
using IntoChat.Modules.AI.Calls.Application;
using IntoChat.Modules.AI.Calls.Domain;
using IntoChat.Modules.AI.Calls.Infrastructure;
using IntoChat.Modules.AI.Connections;
using IntoChat.Modules.AI.Models;
using IntoChat.Modules.AI.Voice;
using IntoChat.Modules.Devices.Runtimes.SherpaOnnx;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Modules.AI.Media;

public sealed partial class MediaModule
{
    public const string ManifestName = "ai-media";
    internal const string GeminiHttpClientName = "ai.media.gemini";

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddEgressClient(GeminiHttpClientName, EgressPolicy.Public);
        services.AddEgressClient(LiveKitMediaRoomAdapter.HttpClientName, EgressPolicy.LoopbackAllowed);
        services.AddEgressClient(CloudRtcCallTransport.HttpClientName, EgressPolicy.Public);
        services.TryAddSingleton<ISherpaVoiceEngine, SherpaVoiceEngine>();
        services.TryAddSingleton<IRealtimeClientProvider, RealtimeClientProvider>();
        services.TryAddSingleton<IAudioConverter, OggOpusToWavConverter>();
        services.TryAddSingleton<IPcmAudioDecoder, VoicePcmAudioDecoder>();
        services.TryAddSingleton<TranscriptionService>();
        services.TryAddSingleton<IAttachmentVoiceTranscriber, AttachmentVoiceTranscriber>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IAiMediaExtension, AiMediaExtension>());
        ConfigureCallsAndVoiceServices(services);
    }

    private static void ConfigureCallsAndVoiceServices(IServiceCollection services)
    {
        services.TryAddSingleton<TalkTicketStore>();
        services.TryAddSingleton<IVoiceClients, VoiceClients>();
        services.TryAddSingleton<CallAuthority>(sp => new CallAuthority(sp.GetService<IFriendCheck>(), sp.GetService<TimeProvider>()));
        services.TryAddSingleton<ICallRoomRepository, NeuronCallRoomRepository>();
        services.TryAddSingleton<LiveKitMediaRoomAdapter>();
        services.TryAddSingleton<MeshDirectCallSignalBroker>();
        services.TryAddSingleton<CloudRtcCallTransport>();
        services.TryAddSingleton<MeshCallTransport>();
        services.TryAddSingleton<CallTransportResolver>(static sp => new CallTransportResolver(
        [
            sp.GetRequiredService<CloudRtcCallTransport>(),
            sp.GetRequiredService<LiveKitMediaRoomAdapter>(),
            sp.GetRequiredService<MeshCallTransport>(),
        ]));
        services.TryAddSingleton<ICallTransportResolver>(static sp => sp.GetRequiredService<CallTransportResolver>());
        services.TryAddSingleton<ICallTransport>(static sp => sp.GetRequiredService<CallTransportResolver>());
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
