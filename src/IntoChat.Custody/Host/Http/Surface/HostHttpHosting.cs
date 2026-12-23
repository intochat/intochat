using IntoChat.Host.Boot;
using IntoChat.Host.Configuration;
using IntoChat.Host.ServiceDefaults;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Host.Http.Surface;

public static class HostHttpHosting
{
    public static IServiceCollection AddPlatformHttpServices(this IServiceCollection services)
    {
        IntoChatOSHostConventions.EnsureRegistered();
        services.AddForwardedHeadersSetup();
        services.AddProblemDetails();
        services.AddKernelCors();
        return services;
    }

    public static WebApplication UsePlatformHttpBase(this WebApplication app)
    {
        app.UseProblemDetailsExceptionHandler();
        app.UseKernelCors();
        app.UseModuleHttpSurfaces();
        app.UseAuthentication();
        app.UseAuthorization();
        return app;
    }
}
