using Microsoft.AspNetCore.Builder;

namespace IntoChat.OS.Host.Http.Surface;

public interface IHttpSurface
{
    void Map(IApplicationBuilder app);
}
