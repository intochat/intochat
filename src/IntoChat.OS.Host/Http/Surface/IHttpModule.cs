using Microsoft.AspNetCore.Routing;

namespace IntoChat.OS.Host.Http.Surface;

public interface IHttpModule
{
    void Configure(IEndpointRouteBuilder endpoints);
}
