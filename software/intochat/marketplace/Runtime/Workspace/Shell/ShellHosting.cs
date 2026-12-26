using IntoChat.Software.Marketplace.Runtime.Workspace.Browser;
using IntoChat.Software.Marketplace.Runtime.Workspace.Shell.Shared;
using IntoChat.Sdk.UI.Host.Protocol.Workspace;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Shell;

internal static class ShellHosting
{
    public const string ModuleName = "shell";

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.TryAddSingleton<IntoChat.Sdk.UI.Host.Protocol.Screens.IScreenTargetResolver, Screens.ScreenTargetResolver>();
    }

    public static void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        Workspace.WorkspaceEndpoints.Map(endpoints);
        AppUiEndpoints.Map(endpoints);
        ConfirmationEndpoints.Map(endpoints);
        WebBrowserEndpoints.Map(endpoints);
    }
}