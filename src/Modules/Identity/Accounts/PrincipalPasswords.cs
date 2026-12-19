using System.Text.RegularExpressions;
using DigitalBrain.Capabilities.Identity;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Modules.Identity.External;
using Microsoft.AspNetCore.Identity;

namespace IntoChat.OS.Modules.Identity.Accounts;

internal sealed partial class PrincipalPasswords(IIdentityClient identity, BrainBirths births, AuthorityNeurons neurons)
{
    private static readonly PasswordHasher<string> Passwords = new();

    private IPrincipalCredential Credential(string principalId) => neurons.Credential(principalId);

    public async Task<Member> Register(string principalId, string password, string displayName)
    {
        ValidateRegistration(principalId, password);
        var credential = Credential(principalId);
        if (await Own(credential.Hash) is { } existing)
        {
            if (Passwords.VerifyHashedPassword(principalId, existing, password) == PasswordVerificationResult.Failed)
            {
                throw new InvalidOperationException("That username is unavailable.");
            }

            return await births.Born((await identity.CompleteRegistration(principalId))
                ?? await identity.RegisterPrincipal(principalId, displayName));
        }

        var hash = Passwords.HashPassword(principalId, password);
        if (!await Own(() => credential.TryCreate(hash))) { throw new InvalidOperationException("That username is unavailable."); }
        return await CompleteNewRegistrationAsync(credential, hash, principalId, displayName).ConfigureAwait(false);
    }

    private async Task<Member> CompleteNewRegistrationAsync(IPrincipalCredential credential, string hash, string principalId, string displayName)
    {
        try
        {
            var registered = await identity.RegisterPrincipal(principalId, displayName);
            return await births.Born(registered);
        }
        catch (Exception refused) when (refused is InvalidOperationException or UnauthorizedAccessException or ArgumentException)
        {
            await Own(async () => { await credential.Remove(hash); return true; });
            throw;
        }
    }

    public async Task<Member> RegisterAndClaim(
        string principalId, string password, string displayName, string ephemeralBrainId, BrainClaimService claimService, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(claimService);
        ValidateRegistration(principalId, password);
        if (!string.IsNullOrWhiteSpace(principalId) && await identity.IsRegistered(principalId).WaitAsync(ct))
        {
            throw new InvalidOperationException("That username is unavailable.");
        }

        var credential = Credential(principalId);
        if (await Own(credential.Hash) is { } existing)
        {
            if (Passwords.VerifyHashedPassword(principalId, existing, password) == PasswordVerificationResult.Failed)
            {
                throw new InvalidOperationException("That username is unavailable.");
            }

            return await claimService.ClaimAsync(ephemeralBrainId, principalId, displayName, ct);
        }

        var hash = Passwords.HashPassword(principalId, password);
        if (!await Own(() => credential.TryCreate(hash))) { throw new InvalidOperationException("That username is unavailable."); }
        return await ExecuteClaimWithCleanupAsync(credential, hash, ephemeralBrainId, principalId, displayName, claimService, ct).ConfigureAwait(false);
    }

    private async Task<Member> ExecuteClaimWithCleanupAsync(
        IPrincipalCredential credential, string hash, string ephemeralBrainId, string principalId, string displayName,
        BrainClaimService claimService, CancellationToken ct)
    {
        try { return await claimService.ClaimAsync(ephemeralBrainId, principalId, displayName, ct); }
        catch (Exception refused) when (refused is InvalidOperationException or UnauthorizedAccessException or ArgumentException)
        {
            await Own(async () => { await credential.Remove(hash); return true; });
            throw;
        }
    }

    private static void ValidateRegistration(string principalId, string password)
    {
        if (principalId is null || principalId.Length is 0 or > 80 || !Username().IsMatch(principalId))
        {
            throw new ArgumentException("Use a lowercase username containing letters, numbers and hyphens.");
        }

        if (password is null || password.Length is < 12 or > 256)
        {
            throw new ArgumentException("Use a password between 12 and 256 characters.");
        }

        if (principalId is "owner" or "integrations"
            || principalId.StartsWith(ExternalSignIn.PrincipalPrefix, StringComparison.Ordinal)
            || principalId.StartsWith(GuestSurface.BrainPrefix, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("That username is unavailable.");
        }
    }

    public async Task<Member?> Authenticate(string principalId, string password)
    {
        if (string.IsNullOrEmpty(principalId) || string.IsNullOrEmpty(password) || password.Length > 256) { return null; }
        var credential = Credential(principalId);
        if (await Own(credential.Hash) is not { } hash) { return null; }
        var result = Passwords.VerifyHashedPassword(principalId, hash, password);
        if (result == PasswordVerificationResult.Failed) { return null; }

        if (result == PasswordVerificationResult.SuccessRehashNeeded)
        {
            await Own(async () => { await credential.Rehash(Passwords.HashPassword(principalId, password)); return true; });
        }

        return await identity.CompleteRegistration(principalId) is { } provision ? await births.Born(provision) : null;
    }

    private async Task<T> Own<T>(Func<Task<T>> call)
    {
        using var own = neurons.Own();
        return await call();
    }

    [GeneratedRegex("^[a-z0-9][a-z0-9-]*$")]
    private static partial Regex Username();
}
