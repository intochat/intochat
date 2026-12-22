using IntoChat.Modules;
using IntoChat.Modules.Configuration;
using IntoChat.Modules.Options;
using IntoChat.Host.Http.Surface;
using IntoChat.Modules.Flutter.Workspace;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Modules.Flutter;

public static class FlutterHosting
{
    public const string ModuleName = "flutter";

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
