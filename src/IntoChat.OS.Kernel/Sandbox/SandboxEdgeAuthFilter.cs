using DigitalBrain;
using IntoChat.OS.Host.Surface;
using IntoChat.OS.Kernel.Composition.Kernel;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Kernel.Sandbox;

internal static partial class SandboxEdgeEndpoints
{
    internal static bool TryAuthenticateToken(
        string? token,
        string? claimedBrain,
        string? claimedApp,
        AppTokenService tokens,
        out VerifiedAppToken identity)
    {
        identity = null!;
        if (!tokens.TryVerify(token, out var verified) || verified is null)
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(claimedBrain)
            && !string.Equals(claimedBrain, verified.BrainId, StringComparison.Ordinal))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(claimedApp)
            && !string.Equals(claimedApp, verified.AppKey, StringComparison.Ordinal))
        {
            return false;
        }

        identity = verified;
        return true;
    }

    internal static void EnforceTokenScope(VerifiedAppToken identity, string requestedContract)
    {
        ArgumentNullException.ThrowIfNull(identity);
        if (!identity.IsScoped)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(requestedContract))
        {
            throw new UnauthorizedAccessException("Scoped AppToken rejected empty contract invocation.");
        }

        var resolvedType = KernelInvocationSink.ContractOf(requestedContract);
        if (NeuronContractDiscovery.IsAuthorityContract(requestedContract)
            || (resolvedType is not null && NeuronContractDiscovery.IsAuthorityOrInternal(resolvedType)))
        {
            throw new UnauthorizedAccessException(
                $"Contract '{requestedContract}' is restricted and cannot be invoked with a scoped AppToken.");
        }

        var allowed = identity.AllowedContracts ?? [];
        if (!NeuronContractDiscovery.IsContractAllowed(requestedContract, resolvedType, allowed))
        {
            var granted = allowed.Length == 0 ? "<none>" : string.Join(", ", allowed);
            throw new UnauthorizedAccessException(
                $"Contract '{requestedContract}' is outside the scoped AppToken's granted contracts [{granted}].");
        }
    }

    private static bool TryAuthenticate(
        HttpRequest request,
        AppTokenService tokens,
        out VerifiedAppToken identity)
        => TryAuthenticateToken(
            request.Headers["X-App-Token"].FirstOrDefault(),
            request.Headers["X-Brain-Id"].FirstOrDefault(),
            request.Headers["X-App-Key"].FirstOrDefault(),
            tokens,
            out identity);

    private static async Task<DigitalBrain.Access.Caller?> CreateEdgeCallerAsync(VerifiedAppToken identity, IServiceProvider services)
    {
        var edge = services.GetService<DigitalBrain.Access.EdgeAuthority>();
        if (edge is null)
        {
            return null;
        }

        var identityClient = services.GetService<IIdentityClient>();
        var stamp = await BrainOwners.ResolveOrFallbackStampAsync(identityClient, new BrainId(identity.BrainId)).ConfigureAwait(false);
        return stamp.ToAppCaller(edge, identity.AppKey);
    }
}
