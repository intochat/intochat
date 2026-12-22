using IntoChat.OS.Components;
using IntoChat.OS.Invocation;
using IntoChat.OS.Host.Conversations;
using IntoChat.OS.Modules.Apps.Routing;
using IntoChat.OS.Modules.Apps.Spaces;
using IntoChat.OS.Modules.ArtCraft.Backends;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.OS.Modules.Apps;

public sealed partial class WorkspaceModule
{
    static partial void ConfigureShellServices(IServiceCollection services, IConfiguration configuration)
    {
        RuntimeProtocol.Register(WorkspaceJsonContext.Default);
        RuntimeProtocol.Register(ChatWorkspaceJsonContext.Default);

        services.TryAddSingleton<IBrainOwners, IdentityBrainOwners>();
        services.TryAddSingleton<FriendsFriendCheck>();
        services.TryAddSingleton<IFriendCheck>(static sp => sp.GetRequiredService<FriendsFriendCheck>());
        services.TryAddSingleton<IFriendPeerDirectory>(static sp => sp.GetRequiredService<FriendsFriendCheck>());

        services.AddHostedService<AppMenuHost>();
        services.AddHostedService<FilesHost>();
        StorageContentHosting.AddServices(services);

        services.TryAddSingleton<ArtCraftStudioDocumentNotifier>();
        services.TryAddSingleton<IStudioDocumentNotifier>(static sp => sp.GetRequiredService<ArtCraftStudioDocumentNotifier>());
        services.TryAddSingleton<IStudio3dDocumentSink>(static sp => sp.GetRequiredService<ArtCraftStudioDocumentNotifier>());

        services.TryAddSingleton(new ConversationDefaults(
            DefaultAgentId: "ino",
            LegacyAgentKeyPrefix: "ino/conversations/",
            AllowedInviteSurfaces: ["chat.workspace", "friends.links", "app.settings"]));
    }

    static partial void MapShellEndpoints(IEndpointRouteBuilder endpoints)
    {
        AppsEndpoints.Map(endpoints);
        ArtCraftWebEndpoints.Map(endpoints);
        SpaceEndpoints.Map(endpoints);
    }
}
