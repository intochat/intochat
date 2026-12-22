using IntoChat.OS.Capabilities.Identity;

namespace IntoChat.OS.Host.Http.Surface;

public interface IBrainAccess
{
    ValueTask<Member?> MemberAsync(string principalId, string accountId, string brainId, CancellationToken cancellationToken = default);
}
