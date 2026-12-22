using IntoChat.OS.Capabilities.Identity;
using Microsoft.AspNetCore.Http;

namespace IntoChat.OS.Host.Http;

public interface ISessionIssuer
{
    Task<SessionIssued> IssueAsync(HttpContext http, SessionRequest request, CancellationToken cancellationToken = default);
    Task EndAsync(HttpContext http, CancellationToken cancellationToken = default);
}
