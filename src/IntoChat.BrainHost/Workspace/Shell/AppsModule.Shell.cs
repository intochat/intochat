using IntoChat.Access;
using IntoChat.Chat;
using IntoChat.Invocation;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Modules.Apps;

public sealed partial class WorkspaceModule
{
    static partial void ConfigureShellServices(IServiceCollection services, IConfiguration configuration)
    {
        RuntimeProtocol.Register(WorkspaceJsonContext.Default);
        RuntimeProtocol.Register(ChatJsonContext.Default);

        services.TryAddSingleton<IBrainOwners, IdentityBrainOwners>();
        services.TryAddSingleton<FriendsFriendCheck>();
        services.TryAddSingleton<IFriendCheck>(static sp => sp.GetRequiredService<FriendsFriendCheck>());
        services.TryAddSingleton<IFriendPeerDirectory>(static sp => sp.GetRequiredService<FriendsFriendCheck>());

        services.TryAddSingleton<ArtCraftStudioDocumentNotifier>();
        services.TryAddSingleton<IStudioDocumentNotifier>(static sp => sp.GetRequiredService<ArtCraftStudioDocumentNotifier>());
    }

    static partial void MapShellEndpoints(IEndpointRouteBuilder endpoints)
    {
        AppsEndpoints.Map(endpoints);
        ArtCraftWebEndpoints.Map(endpoints);
    }
}

internal sealed class IdentityBrainOwners(IntoChat.Capabilities.Identity.IIdentity identity) : IBrainOwners
{
    public async Task<string?> OwnerAccount(BrainId brain, CancellationToken cancellationToken = default)
        => (await identity.OwnerOfBrain(brain.Value, cancellationToken).ConfigureAwait(true))?.AccountId;
}
