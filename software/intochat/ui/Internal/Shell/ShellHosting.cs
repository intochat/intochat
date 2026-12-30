using IntoChat.Sdk.Identity.Http;
using IntoChat.Sdk.Sandbox.Install;
using IntoChat.Software.UI.Internal.Shell.Shared;
using IntoChat.Software.UI.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Software.UI.Internal.Shell;

internal static class ShellHosting
{
    public const string ModuleName = "shell";

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.TryAddSingleton<IScreenTargetResolver, Screens.ScreenTargetResolver>();
    }

    public static void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        Workspace.WorkspaceEndpoints.Map(endpoints);
        var apps = BrainRouteGroups.Brain(endpoints, "/apps").AddEndpointFilter(ModuleRouteGuard.Guard);
        UiNodeEndpoints.Map(apps);
        ScreenViewEndpoints.Map(apps);
        var brainRoutes = BrainRouteGroups.Brain(endpoints).AddEndpointFilter(ModuleRouteGuard.Guard);
        WorkspaceProjectionEndpoints.Map(brainRoutes);
        WorkspaceEventStream.Map(brainRoutes);
        CompanionEndpoints.Map(brainRoutes);
        ScreenActionEndpoints.Map(brainRoutes);
        ConfirmationEndpoints.Map(endpoints);
    }
}
