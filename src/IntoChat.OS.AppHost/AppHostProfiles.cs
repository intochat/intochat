using System.Net.Sockets;
using IntoChat.OS.Aspire.Hosting;
using IntoChat.OS.Modules.AI.Models;

namespace IntoChat.OS.AppHost;

/// <summary>
/// Predefined deployment profiles for IntoChat.OS Aspire AppHost.
/// Keeps <c>AppHost.cs</c> minimal and lets you switch between Local, Cloud, and Hybrid in one line.
/// </summary>
internal static class AppHostProfiles
{
    public static IntoChatOSBuilder UseLocalProfile(this IntoChatOSBuilder os) => os
        .WithAI(ai => ai
            .Device(d => d.Roles(r => r
                .Chat(KnownModels.Gemma412B)
                .Embed(KnownModels.TextEmbedding3Small)
                .Hear(KnownModels.WhisperLargeV3Turbo)
                .Speak(KnownModels.Kokoro82M)))
            .Web(w => w.MicrosoftLearn().Brave().SearXng()))
        .WithInfrastructure(infra => infra
            .Postgres(ResourceBacking.Off)
            .ClickHouse(ResourceBacking.Off)
            .Playwright(ResourceBacking.Off)
            .ArtCraft(ResourceBacking.ExplicitStart)
            .Sandbox(ResourceBacking.LocalContainer));

    public static IntoChatOSBuilder UseCloudProfile(this IntoChatOSBuilder os) => os
        .WithOptionalSecret("openai-api-key", "OpenAI__ApiKey")
        .WithAI(ai => ai
            .Cloud(c => c.AzureFoundry().Roles(r => r
                .Chat(KnownModels.DeepSeekV41Flash)
                .Fast(KnownModels.Gpt54Nano)
                .Think(KnownModels.Gpt56Sol)
                .Hear(KnownModels.Gpt4oTranscribe)
                .Speak(KnownModels.Gpt4oMiniTts)
                .Talk(KnownModels.GptRealtime)
                .Embed(KnownModels.TextEmbedding3Small)
                .Image(KnownModels.GptImage1)))
            .Web(w => w.MicrosoftLearn().Brave().SearXng()))
        .WithInfrastructure(infra => infra
            .Postgres(ResourceBacking.Off)
            .ClickHouse(ResourceBacking.Off)
            .Playwright(ResourceBacking.Off)
            .ArtCraft(ResourceBacking.ExplicitStart)
            .Sandbox(ResourceBacking.LocalContainer));

    public static IntoChatOSBuilder UseHybridProfile(this IntoChatOSBuilder os) => os
        .WithOptionalSecret("openai-api-key", "OpenAI__ApiKey")
        .WithAI(ai => ai
            .Device(d => d.Roles(r => r
                .Chat(KnownModels.Gemma412B)
                .Embed(KnownModels.TextEmbedding3Small)
                .Hear(KnownModels.WhisperLargeV3Turbo)
                .Speak(KnownModels.Kokoro82M)))
            .Cloud(c => c.AzureFoundry().Roles(r => r
                .Chat(KnownModels.DeepSeekV41Flash)
                .Fast(KnownModels.Gpt54Nano)
                .Think(KnownModels.Gpt56Sol)
                .Hear(KnownModels.Gpt4oTranscribe)
                .Speak(KnownModels.Gpt4oMiniTts)
                .Talk(KnownModels.GptRealtime)
                .Embed(KnownModels.TextEmbedding3Small)
                .Image(KnownModels.GptImage1)))
            .Web(w => w.MicrosoftLearn().Brave().SearXng()))
        .WithInfrastructure(infra => infra
            .Postgres(ResourceBacking.Off)
            .ClickHouse(ResourceBacking.Off)
            .Playwright(ResourceBacking.Off)
            .ArtCraft(ResourceBacking.ExplicitStart)
            .Sandbox(ResourceBacking.LocalContainer));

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
            .WithHttpEndpoint(port: 7880, targetPort: 7880, name: "ws")
            .WithEndpoint(port: 7881, targetPort: 7881, name: "rtc-tcp")
            .WithEndpoint(port: 7882, targetPort: 7882, protocol: ProtocolType.Udp, name: "rtc-udp");
}
