using DigitalBrain.Access;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace DigitalBrain.Runtime.Http.Surface;

public static class HttpCaller
{
    public static Caller? Current(HttpContext http)
    {
        ArgumentNullException.ThrowIfNull(http);
        return http.RequestServices.GetService<ICallerAmbient>()?.Current;
    }

    public static Actor.Person RequiredPerson(HttpContext http)
        => Current(http)?.For ?? throw new UnauthorizedAccessException("The request carries no caller acting for a person.");
}
