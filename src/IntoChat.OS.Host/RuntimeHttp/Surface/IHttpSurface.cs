using Microsoft.AspNetCore.Builder;

namespace DigitalBrain.Runtime.Http.Surface;

public interface IHttpSurface
{
    void Map(IApplicationBuilder app);
}
