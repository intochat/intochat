using Microsoft.AspNetCore.Builder;

namespace IntoChat.Host.Http.Surface;

public interface IHttpSurface
{
    void Map(IApplicationBuilder app);
}
