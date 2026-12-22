using DigitalBrain.Capabilities.Identity;
using Microsoft.AspNetCore.Http;

namespace DigitalBrain.Runtime.Http;

public interface ISessionIssuer
{
    Task<SessionIssued> IssueAsync(HttpContext http, SessionRequest request, CancellationToken cancellationToken = default);
    Task EndAsync(HttpContext http, CancellationToken cancellationToken = default);
}
