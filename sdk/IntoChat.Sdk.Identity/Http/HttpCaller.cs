using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Sdk.Identity.Http;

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
