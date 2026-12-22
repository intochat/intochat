using Microsoft.AspNetCore.Routing;

namespace IntoChat.Modules.AI;

public interface IAiMediaExtension
{
    void MapEndpoints(IEndpointRouteBuilder endpoints);
}
