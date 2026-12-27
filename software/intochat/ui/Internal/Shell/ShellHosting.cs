using IntoChat.Software.UI.Internal.Shell.Shared;
using IntoChat.Software.UI.Contracts;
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
        AppUiEndpoints.Map(endpoints);
        ConfirmationEndpoints.Map(endpoints);
    }
}
