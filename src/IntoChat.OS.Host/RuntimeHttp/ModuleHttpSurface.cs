using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace DigitalBrain.Runtime.Http;

public interface IModuleHttpSurface
{
    void Map(IEndpointRouteBuilder brainGroup);
}

public static class ModuleHttpSurfaces
{
    public static IServiceCollection AddModuleHttpSurface<[System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicConstructors)] T>(this IServiceCollection services) where T : class, IModuleHttpSurface
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IModuleHttpSurface, T>());
        return services;
    }

    public static RouteGroupBuilder MapModuleHttpSurfaces(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        var group = endpoints.MapGroup("");
        group.AddEndpointFilter(RequireSession);
        foreach (var surface in endpoints.ServiceProvider.GetServices<IModuleHttpSurface>()) { surface.Map(group); }
        Surface.JournalTailEndpoints.Map(group);
        return group;
    }

    private static async ValueTask<object?> RequireSession(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        if (http.GetEndpoint()?.Metadata.GetMetadata<IAllowAnonymous>() is not null || http.User.Identity?.IsAuthenticated == true)
        {
            return await next(context).ConfigureAwait(false);
        }
        return Results.Unauthorized();
    }
}
