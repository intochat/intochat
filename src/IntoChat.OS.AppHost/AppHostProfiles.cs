using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using IntoChat.OS.Aspire.Hosting;
using IntoChat.OS.Modules.AI.Models;

namespace IntoChat.OS.AppHost;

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
        if (string.IsNullOrWhiteSpace(builder.Configuration["IntoChatOS:Modules:artcraft:Enabled"]))
        {
            builder.Configuration["IntoChatOS:Modules:artcraft:Enabled"] = "true";
        }

        return OperatingSystemHosting.AddIntoChatOS(builder, name, hosting).UseProfile(profile);
    }

    public static IResourceBuilder<IntoChatOSResource> UseLocalProfile(this IResourceBuilder<IntoChatOSResource> os) => os.UseProfile(AIProfile.Local);
    public static IResourceBuilder<IntoChatOSResource> UseCloudProfile(this IResourceBuilder<IntoChatOSResource> os) => os.UseProfile(AIProfile.Cloud);
    public static IResourceBuilder<IntoChatOSResource> UseHybridProfile(this IResourceBuilder<IntoChatOSResource> os) => os.UseProfile(AIProfile.Hybrid);
    public static IResourceBuilder<IntoChatOSResource> UseSovereignJarvisProfile(this IResourceBuilder<IntoChatOSResource> os) => os.UseProfile(AIProfile.SovereignJarvis);

    public static IResourceBuilder<IntoChatOSResource> UseProfile(this IResourceBuilder<IntoChatOSResource> os, AIProfile profile)
    {
        ArgumentNullException.ThrowIfNull(os);
        var artcraftBacking = IsArtCraftOptedOut(os) ? ResourceBacking.Off : ResourceBacking.LocalContainer;
        return os
            .WithAI(ai => ai
                .Profile(profile)
                .Web(w => w.MicrosoftLearn().Brave().SearXng()))
            .WithInfrastructure(infra => infra
                .Postgres(ResourceBacking.Off)
                .ClickHouse(ResourceBacking.Off)
                .Playwright(ResourceBacking.Off)
                .Azurite(ResourceBacking.Off)
                .ArtCraft(artcraftBacking)
                .Sandbox(ResourceBacking.Off));
    }

    private static bool IsArtCraftOptedOut(IResourceBuilder<IntoChatOSResource> os)
        => string.Equals(os.ApplicationBuilder.Configuration["IntoChatOS:Modules:artcraft:Enabled"], "false", StringComparison.OrdinalIgnoreCase);
}
