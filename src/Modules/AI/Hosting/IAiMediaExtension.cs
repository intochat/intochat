using Microsoft.AspNetCore.Routing;

namespace IntoChat.OS.Modules.AI;

public interface IAiMediaExtension
{
    void MapEndpoints(IEndpointRouteBuilder endpoints);
}
