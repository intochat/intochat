using IntoChat.UI.Protocol.Workspace;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.UI.Protocol;

internal static class ShellHosting
{
    public const string ModuleName = "shell";

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.TryAddSingleton<Screens.IScreenTargetResolver, Screens.ScreenTargetResolver>();
    }

    public static void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        WorkspaceEndpoints.Map(endpoints);
        AppUiEndpoints.Map(endpoints);
        ConfirmationEndpoints.Map(endpoints);
        WebBrowser.WebBrowserEndpoints.Map(endpoints);
    }
}