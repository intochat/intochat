using DigitalBrain;

namespace IntoChat.Modules.Apps;

public interface IBrainOwners
{
    Task<string?> OwnerAccount(BrainId brain, CancellationToken cancellationToken = default);

    async Task<(string Principal, string Account)?> OwnerIdentity(BrainId brain, CancellationToken cancellationToken = default)
        => await OwnerAccount(brain, cancellationToken).ConfigureAwait(false) is { Length: > 0 } account
            ? (account, account)
            : null;
}
