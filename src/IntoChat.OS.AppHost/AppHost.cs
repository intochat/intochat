using IntoChat.OS.Aspire.Hosting;
using IntoChat.OS.Modules.AI.Models;

var builder = DistributedApplication.CreateBuilder(args);
builder.AddIntoChatOSPipelines();

// The deployment. IntoChatOS:Topology picks the side: local → Device, cloud → Cloud, local+cloud → both.
// IntoChatOS:Modules:<id>:Enabled=false switches a module off; IntoChatOS:Modules:<id>:Options:* overrides what is stated here.
builder.AddIntoChatOS("Modules")
    .WithOptionalSecret("openai-api-key", "OpenAI__ApiKey")
    .WithAI(ai => ai
        .Device(deployment => deployment
            .Roles(role => role
                .Hear(KnownModels.WhisperLargeV3Turbo)
                .Speak(KnownModels.Kokoro82M)))
        .Cloud(c => c.AzureFoundry()
                     .Roles(r => r.Chat(KnownModels.DeepSeekV41Flash)
                                  .Fast(KnownModels.Gpt54Nano)
                                  .Think(KnownModels.Gpt56Sol)
                                  .Hear(KnownModels.Gpt4oTranscribe)
                                  .Speak(KnownModels.Gpt4oMiniTts)
                                  .Talk(KnownModels.GptRealtime)
                                  .Embed(KnownModels.TextEmbedding3Small)
                                  .Image(KnownModels.GptImage1)))
        .Web(w => w.MicrosoftLearn().Brave().SearXng()))
    // Switch any backing to ResourceBacking.LocalContainer to provision local Docker containers on boot, or ExplicitStart for 1-click dashboard start.
    .WithInfrastructure(infra => infra
        .Postgres(ResourceBacking.Off)
        .ClickHouse(ResourceBacking.Off)
        .Playwright(ResourceBacking.Off)
        .ArtCraft(ResourceBacking.ExplicitStart)
        .Sandbox(ResourceBacking.LocalContainer))
    .AddKernel("../IntoChat.OS.Kernel/IntoChat.OS.Kernel.csproj");

// Qdrant vector database for IQdrant typed neuron + built-in Qdrant Web Dashboard UI (/dashboard).
var qdrant = builder.AddContainer("qdrant", "qdrant/qdrant", "latest")
    .WithHttpEndpoint(port: 6333, targetPort: 6333, name: "http")
    .WithEndpoint(port: 6334, targetPort: 6334, name: "grpc")
    .WithVolume("intochat-qdrant-data", "/qdrant/storage")
    .WithUrlForEndpoint("http", u =>
    {
        u.DisplayText = "Qdrant Dashboard UI";
        u.Url = "/dashboard";
    });

// WebRTC SFU for 1:1 (You + Ino) and multi-party (You + Friends + Ino) voice & video calls.
// Starts automatically with Aspire; uses LiveKit dev credentials (devkey / secret) unless LiveKit:ServerUrl is configured.
builder.AddContainer("livekit", "livekit/livekit-server", "latest")
    .WithArgs("--dev", "--bind", "0.0.0.0")
    .WithHttpEndpoint(port: 7880, targetPort: 7880, name: "ws")
    .WithEndpoint(port: 7881, targetPort: 7881, name: "rtc-tcp")
    .WithEndpoint(port: 7882, targetPort: 7882, protocol: System.Net.Sockets.ProtocolType.Udp, name: "rtc-udp");

builder.Build().Run();
