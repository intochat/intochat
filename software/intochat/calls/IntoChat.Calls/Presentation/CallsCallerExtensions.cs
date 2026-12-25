using IntoChat.Access;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Modules.AI.Calls.Infrastructure;

internal static class CallsCallerHttpExtensions
{
    public static Caller? GetStampedCaller(this HttpContext http)
    {
        ArgumentNullException.ThrowIfNull(http);
        return http.RequestServices.GetService<ICallerAmbient>()?.Current;
    }
}
