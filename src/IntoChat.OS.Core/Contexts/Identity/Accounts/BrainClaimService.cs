using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Capabilities.Identity;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.AspNetCore.Http;

namespace IntoChat.OS.Modules.Identity.Accounts;

/// <summary>
/// Promotes an active ephemeral brain in-place from RAM into durable persistent storage when its visitor signs in or registers.
/// The ephemeral brain id is read exclusively from the caller's verified HttpOnly session cookie (never from untrusted body/query).
/// </summary>
internal sealed class BrainClaimService(
    EphemeralBrainRegistry ephemeral,
    IIdentityClient identity,
    AuthorityNeurons neurons,
    EdgeAuthority edge,
    Secrets.EphemeralSecretStore? guestSecrets = null)
{
    /// <summary>
    /// Extracts the active ephemeral brain id from the caller's authenticated cookie principal, if present and still live in RAM.
    /// </summary>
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

    /// <summary>
    /// If the current HTTP session is bound to an active ephemeral brain AND <paramref name="ownerPrincipalId"/> does not
    /// already own a durable personal brain, promotes that exact <c>BrainId</c> in-place into durable storage.
    /// When the principal already has a registered personal brain, returns <c>null</c> so sign-in lands cleanly in their
    /// canonical personal brain instead of attaching orphan <c>try-*</c> personal brains.
    /// </summary>
    public async Task<Member?> TryClaimFromSessionAsync(HttpContext http, string ownerPrincipalId, string displayName, CancellationToken ct)
    {
        var ephemeralBrainId = ActiveEphemeralBrainId(http);
        if (ephemeralBrainId is null) { return null; }
        if (await identity.CompleteRegistration(ownerPrincipalId).WaitAsync(ct).ConfigureAwait(false) is not null)
        {
            return null;
        }

        return await ClaimAsync(ephemeralBrainId, ownerPrincipalId, displayName, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Promotes <paramref name="ephemeralBrainId"/> in-place into durable storage for <paramref name="ownerPrincipalId"/>:
    /// 1. Binds the exact <c>BrainId</c> in the durable identity directory (carrying over shipped app grants, stripping the temporary guest grant).
    /// 2. Calls <see cref="DigitalBrain.Brains.IBrain.Claim"/> on the brain neuron, which atomically flushes the RAM <c>BrainLog</c> to encrypted disk,
    ///    saves persistent <see cref="BrainResidency.Persistent"/> state, publishes <c>brain.claimed</c>, and removes the ephemeral registry entry.
    /// </summary>
    public async Task<Member> ClaimAsync(string ephemeralBrainId, string ownerPrincipalId, string displayName, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ephemeralBrainId);
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerPrincipalId);
        if (GuestSurface.IsGuestPrincipal(ownerPrincipalId))
        {
            throw new ArgumentException("An ephemeral try identity cannot claim a brain.", nameof(ownerPrincipalId));
        }

        if (!ephemeral.TryBeginClaim(ephemeralBrainId))
        {
            throw new InvalidOperationException("No active ephemeral brain is available to claim.");
        }

        try
        {
            var carriedGrants = ephemeral.SnapshotCarriedGrants(ephemeralBrainId);
            var provision = await identity.ClaimEphemeralBrain(ephemeralBrainId, ownerPrincipalId, displayName, carriedGrants)
                .WaitAsync(ct).ConfigureAwait(false);

            // The guest's RAM-only secrets move into the claiming owner's durable vault before the brain is promoted, so a failed
            // write fails the claim with the RAM secrets intact; a name the owner already holds keeps the owner's value.
            if (guestSecrets is not null)
            {
                var vault = neurons.Vault(ownerPrincipalId);
                await guestSecrets.PromoteAsync(
                    ephemeralBrainId,
                    name => OwnerHolds(vault, ownerPrincipalId, name),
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
        finally
        {
            ephemeral.EndClaim(ephemeralBrainId);
        }
    }

    // Whether the owner's durable vault already holds name: a resolve that finds nothing is the only answer that lets a guest
    // secret in; any other failure propagates and fails the claim.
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
