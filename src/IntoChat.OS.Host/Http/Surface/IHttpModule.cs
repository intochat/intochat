using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Host.Http.Surface;

public interface IHttpModule
{
    void Configure(IEndpointRouteBuilder endpoints);
}

public sealed class ModuleEndpointMapper(Action<IEndpointRouteBuilder> map) : IHttpModule
{
    private readonly Action<IEndpointRouteBuilder> _map = map ?? throw new ArgumentNullException(nameof(map));

    public void Configure(IEndpointRouteBuilder endpoints) => _map(endpoints);
}

public static class ModuleEndpointExtensions
{
    public static IServiceCollection AddModuleEndpoints(this IServiceCollection services, Action<IEndpointRouteBuilder> map)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(map);
        return services.AddSingleton<IHttpModule>(new ModuleEndpointMapper(map));
    }
}
