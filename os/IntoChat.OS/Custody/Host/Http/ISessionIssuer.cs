using IntoChat.Capabilities.Identity;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using Microsoft.AspNetCore.Http;

namespace IntoChat.Host.Http;

public interface ISessionIssuer
{
    Task<SessionIssued> IssueAsync(HttpContext http, SessionRequest request, CancellationToken cancellationToken = default);
    Task EndAsync(HttpContext http, CancellationToken cancellationToken = default);
}
