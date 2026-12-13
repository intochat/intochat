using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using IntoChat.OS.Aspire.Hosting;
using IntoChat.OS.Modules.AI.Models;

namespace IntoChat.OS.AppHost;

/// <summary>
/// Predefined deployment profiles for IntoChat.OS AppHost.
/// Provider credentials (e.g. OpenAI API key) and runtimes (e.g. Ollama) are auto-provisioned from the active <see cref="AIProfile"/>.
/// </summary>
internal static class AppHostProfiles
{
    public static IResourceBuilder<IntoChatOSResource> AddIntoChatOS(
        this IDistributedApplicationBuilder builder,
        string name,
        AIProfile profile,
        IntoChatOSHostingOptions? hosting = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(profile);
        if (profile.HasDevice && profile.HasCloud && string.IsNullOrWhiteSpace(builder.Configuration[IntoChat.OS.Host.Configuration.IntoChatOSNames.TopologyKey]))
        {
            builder.Configuration[IntoChat.OS.Host.Configuration.IntoChatOSNames.TopologyKey] = IntoChat.OS.Host.Configuration.IntoChatOSNames.TopologyLocalCloud;
        }

        return OperatingSystemHosting.AddIntoChatOS(builder, name, hosting)
            .UseProfile(profile);
    }

    public static IResourceBuilder<IntoChatOSResource> UseLocalProfile(this IResourceBuilder<IntoChatOSResource> os) => os.UseProfile(AIProfile.Local);

    public static IResourceBuilder<IntoChatOSResource> UseCloudProfile(this IResourceBuilder<IntoChatOSResource> os) => os.UseProfile(AIProfile.Cloud);

    public static IResourceBuilder<IntoChatOSResource> UseHybridProfile(this IResourceBuilder<IntoChatOSResource> os) => os.UseProfile(AIProfile.Hybrid);

    public static IResourceBuilder<IntoChatOSResource> UseSovereignJarvisProfile(this IResourceBuilder<IntoChatOSResource> os) => os.UseProfile(AIProfile.SovereignJarvis);

    public static IResourceBuilder<IntoChatOSResource> UseProfile(this IResourceBuilder<IntoChatOSResource> os, AIProfile profile) => os
        .WithAI(ai => ai
            .Profile(profile)
            .Web(w => w.MicrosoftLearn().Brave().SearXng()))
        .WithInfrastructure(infra => infra
            .Postgres(ResourceBacking.Off)
            .ClickHouse(ResourceBacking.Off)
            .Playwright(ResourceBacking.Off)
            .Azurite(ResourceBacking.Off)
            .ArtCraft(ResourceBacking.Off)
            .Sandbox(ResourceBacking.Off));
}
