using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;

namespace IntoChat.Sdk.Identity.Http;

public interface IBrainAccess
{
    ValueTask<Member?> MemberAsync(string principalId, string accountId, string brainId, CancellationToken cancellationToken = default);
}
