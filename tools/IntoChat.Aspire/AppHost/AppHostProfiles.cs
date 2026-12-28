using IntoChat.Aspire.Hosting;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Models;

namespace IntoChat.AppHost;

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

        return OperatingSystemHosting.AddIntoChatOS(builder, name, hosting).UseProfile(profile);
    }

    public static IResourceBuilder<IntoChatOSResource> UseLocalProfile(this IResourceBuilder<IntoChatOSResource> os) => os.UseProfile(AIProfile.Local);
    public static IResourceBuilder<IntoChatOSResource> UseCloudProfile(this IResourceBuilder<IntoChatOSResource> os) => os.UseProfile(AIProfile.Cloud);
    public static IResourceBuilder<IntoChatOSResource> UseHybridProfile(this IResourceBuilder<IntoChatOSResource> os) => os.UseProfile(AIProfile.Hybrid);
    public static IResourceBuilder<IntoChatOSResource> UseSovereignJarvisProfile(this IResourceBuilder<IntoChatOSResource> os) => os.UseProfile(AIProfile.SovereignJarvis);

    public static IResourceBuilder<IntoChatOSResource> UseProfile(this IResourceBuilder<IntoChatOSResource> os, AIProfile profile)
    {
        ArgumentNullException.ThrowIfNull(os);
        var artcraftBacking = IsArtCraftOptedIn(os) ? ResourceBacking.LocalContainer : ResourceBacking.Off;
        return os
            .WithAI(ai => ai
                .Profile(profile)
                .Web(w => w.MicrosoftLearn().Brave().SearXng()))
            .WithInfrastructure(infra => infra
                .Postgres(ResourceBacking.Off)
                .Playwright(ResourceBacking.Off)
                .Azurite(ResourceBacking.Off)
                .ArtCraft(artcraftBacking)
                .Sandbox(ResourceBacking.Off));
    }

    private static bool IsArtCraftOptedIn(IResourceBuilder<IntoChatOSResource> os)
        => string.Equals(os.ApplicationBuilder.Configuration["IntoChatOS:Software:artcraft:suite:UseContainer"], "true", StringComparison.OrdinalIgnoreCase);
}
