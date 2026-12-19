using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Capabilities.Identity;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.AspNetCore.Http;

namespace IntoChat.OS.Modules.Identity.Accounts;

internal sealed class BrainClaimService(
    EphemeralBrainRegistry ephemeral,
    IIdentityClient identity,
    AuthorityNeurons neurons,
    EdgeAuthority edge,
    Secrets.EphemeralSecretStore? guestSecrets = null)
{
    public string? ActiveEphemeralBrainId(HttpContext http)
    {
        ArgumentNullException.ThrowIfNull(http);
        if (http.User.Identity?.IsAuthenticated != true) { return null; }
        var principalId = DigitalBrain.Runtime.Http.SessionPrincipal.PrincipalId(http.User);
        var brainId = http.User.FindFirst(SessionClaims.Brain)?.Value ?? principalId;
        if (string.IsNullOrWhiteSpace(principalId) || string.IsNullOrWhiteSpace(brainId)) { return null; }
        if (!GuestSurface.IsGuestPrincipal(principalId)) { return null; }
        return ephemeral.Contains(brainId) ? brainId : null;
    }

    public async Task<Member?> TryClaimFromSessionAsync(HttpContext http, string ownerPrincipalId, string displayName, CancellationToken ct)
    {
        var ephemeralBrainId = ActiveEphemeralBrainId(http);
        if (ephemeralBrainId is null) { return null; }
        if (await identity.CompleteRegistration(ownerPrincipalId).WaitAsync(ct).ConfigureAwait(false) is not null) { return null; }
        return await ClaimAsync(ephemeralBrainId, ownerPrincipalId, displayName, ct).ConfigureAwait(false);
    }

    public async Task<Member> ClaimAsync(string ephemeralBrainId, string ownerPrincipalId, string displayName, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ephemeralBrainId);
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerPrincipalId);
        if (GuestSurface.IsGuestPrincipal(ownerPrincipalId)) { throw new ArgumentException("An ephemeral try identity cannot claim a brain.", nameof(ownerPrincipalId)); }
        if (!ephemeral.TryBeginClaim(ephemeralBrainId)) { throw new InvalidOperationException("No active ephemeral brain is available to claim."); }

        try
        {
            return await ExecuteClaimAsync(ephemeralBrainId, ownerPrincipalId, displayName, ct).ConfigureAwait(false);
        }
        finally { ephemeral.EndClaim(ephemeralBrainId); }
    }

    private async Task<Member> ExecuteClaimAsync(string ephemeralBrainId, string ownerPrincipalId, string displayName, CancellationToken ct)
    {
        var carriedGrants = ephemeral.SnapshotCarriedGrants(ephemeralBrainId);
        var provision = await identity.ClaimEphemeralBrain(ephemeralBrainId, ownerPrincipalId, displayName, carriedGrants).WaitAsync(ct).ConfigureAwait(false);
        if (guestSecrets is not null)
        {
            var vault = neurons.Vault(ownerPrincipalId);
            await guestSecrets.PromoteAsync(ephemeralBrainId, name => OwnerHolds(vault, ownerPrincipalId, name),
                secret => edge.AsKernel(BrainId.Kernel, () => vault.Set(secret.Name, secret.Label, secret.Value))).ConfigureAwait(false);
        }

        await edge.AsKernel(new BrainId(ephemeralBrainId), async () =>
        {
            await neurons.Brain(ephemeralBrainId).Claim(ownerPrincipalId, provision.Member.AccountId).WaitAsync(ct).ConfigureAwait(false);
            return true;
        }).ConfigureAwait(false);
        ephemeral.MarkPromoted(ephemeralBrainId, ownerPrincipalId);
        return provision.Member;
    }

    private async Task<bool> OwnerHolds(DigitalBrain.Identity.Local.Vault.IVault vault, string owner, string name)
    {
        try
        {
            await edge.AsKernel(BrainId.Kernel, () => vault.Resolve(Secrets.EphemeralSecretStore.Reference(owner, name, name))).ConfigureAwait(false);
            return true;
        }
        catch (InvalidOperationException error) when (error.Message.Contains("not present", StringComparison.Ordinal))
        {
            return false;
        }
    }
}
