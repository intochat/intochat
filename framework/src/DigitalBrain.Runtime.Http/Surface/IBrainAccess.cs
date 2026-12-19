using DigitalBrain.Capabilities.Identity;

namespace DigitalBrain.Runtime.Http.Surface;

public interface IBrainAccess
{
    ValueTask<Member?> MemberAsync(string principalId, string accountId, string brainId, CancellationToken cancellationToken = default);
}
