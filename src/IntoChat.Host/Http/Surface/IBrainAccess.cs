using IntoChat.Capabilities.Identity;

namespace IntoChat.Host.Http.Surface;

public interface IBrainAccess
{
    ValueTask<Member?> MemberAsync(string principalId, string accountId, string brainId, CancellationToken cancellationToken = default);
}
