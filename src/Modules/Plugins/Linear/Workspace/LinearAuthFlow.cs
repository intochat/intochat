using System.Buffers.Text;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using IntoChat.OS.Capabilities.Connections;
using IntoChat.OS.Capabilities.Secrets;
using IntoChat.OS.Modules.Integrations;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Linear;

internal static partial class LinearAuthFlow
{
    public static async Task<string?> BeginSignInAsync(LinearWorkspaceNeuron neuron, CancellationToken cancellationToken)
    {
        if (!string.Equals(neuron.Options.SignIn, LinearOptions.CloudBrokerSignIn, StringComparison.Ordinal)
            || neuron.Broker is not { } broker || !await broker.IsAvailableAsync(cancellationToken).ConfigureAwait(true))
        { return null; }

        var verifier = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        var challenge = Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var start = await broker.StartOAuthAsync(LinearHosting.ManifestName, new BrokerOAuthStartRequest(challenge, "S256", LinearHosting.Connector.OAuthMethods[0].Scopes), cancellationToken).ConfigureAwait(true);
        var secrets = new Dictionary<string, SealedSecret>(neuron.CurrentSnapshot.Secrets, StringComparer.Ordinal)
        {
            [LinearWorkspaceNeuron.VerifierSecretName] = await neuron.SealConnectionSecretAsync(LinearWorkspaceNeuron.VerifierSecretName, verifier).ConfigureAwait(true),
        };
        var now = neuron.UtcNow();
        var lapses = start.ExpiresAt > now && start.ExpiresAt < now + LinearWorkspaceNeuron.LongestSignIn ? start.ExpiresAt : now + LinearWorkspaceNeuron.LongestSignIn;
        await neuron.SaveStateQuietlyAsync(neuron.CurrentSnapshot with { Secrets = secrets, PendingSignInState = start.State, PendingSignInExpiresAt = lapses }).ConfigureAwait(true);
        await neuron.StartReminderAsync(LinearWorkspaceNeuron.SignInTimerName, LinearWorkspaceNeuron.SignInCheck, LinearWorkspaceNeuron.SignInCheck).ConfigureAwait(true);
        return start.AuthorizeUrl;
    }

    public static async Task<bool> TryCompleteSignInAsync(LinearWorkspaceNeuron neuron, CancellationToken cancellationToken)
    {
        if (neuron.CurrentSnapshot.PendingSignInState is not { } state
            || !neuron.CurrentSnapshot.Secrets.TryGetValue(LinearWorkspaceNeuron.VerifierSecretName, out var sealedVerifier)
            || neuron.Broker is not { } broker)
        { neuron.StopReminder(LinearWorkspaceNeuron.SignInTimerName); return false; }

        if (neuron.CurrentSnapshot.PendingSignInExpiresAt is not { } lapses || neuron.UtcNow() >= lapses)
        { await ForgetSignInAsync(neuron).ConfigureAwait(true); return false; }

        var tokens = await PollBrokerTokensAsync(neuron, broker, state, sealedVerifier, cancellationToken).ConfigureAwait(true);
        if (tokens is null) { return false; }
        await ForgetSignInAsync(neuron).ConfigureAwait(true);
        DateTimeOffset? expiresAt = tokens.ExpiresIn is > 0 ? neuron.UtcNow().AddSeconds(tokens.ExpiresIn.Value) : null;
        await neuron.AcceptBrokerGrantAsync(new OAuthGrant("oauth", tokens.AccessToken, tokens.RefreshToken, expiresAt, tokens.Scope ?? "", null, "{}")).ConfigureAwait(true);
        return true;
    }

    public static async Task<bool> TryReadInitialIdentityAsync(LinearWorkspaceNeuron neuron)
    {
        try
        {
            var identity = await neuron.RunWithCredentialAsync((credential, ct) => neuron.Api.ReadIdentityAsync(credential.Value, ct), CancellationToken.None).ConfigureAwait(true);
            await neuron.SaveStateQuietlyAsync(WithIdentity(neuron.CurrentSnapshot, identity)).ConfigureAwait(true);
            return true;
        }
        catch (Exception error) when (error is LinearAccessDeniedException or HttpRequestException or JsonException or KeyNotFoundException)
        {
            await neuron.SaveStateQuietlyAsync(neuron.CurrentSnapshot with { Secrets = new Dictionary<string, SealedSecret>(StringComparer.Ordinal) }).ConfigureAwait(true);
            await neuron.MarkConnectionFailingAsync(error is LinearAccessDeniedException ? error.Message : "Linear could not be reached to confirm the workspace.").ConfigureAwait(true);
            return false;
        }
    }

    public static LinearWorkspaceState WithIdentity(LinearWorkspaceState snapshot, LinearIdentity identity)
    {
        var changed = !string.Equals(identity.OrganizationId, snapshot.OrganizationId, StringComparison.Ordinal);
        var basis = changed ? snapshot with { KnownIssues = [], ProcessedDeliveries = [], IssuesSyncedAt = null, CommentsSyncedAt = null, LastWebhookAt = null } : snapshot;
        return basis with { OrganizationId = identity.OrganizationId, OrganizationName = identity.OrganizationName, UrlKey = identity.UrlKey, ViewerName = identity.ViewerName, Account = identity.OrganizationName };
    }

    private static async Task<BrokerTokens?> PollBrokerTokensAsync(
        LinearWorkspaceNeuron neuron, IIntegrationCloudBroker broker, string state, SealedSecret sealedVerifier, CancellationToken ct)
    {
        try { return await broker.CompleteOAuthAsync(LinearHosting.ManifestName, new BrokerOAuthCompleteRequest(state, await neuron.OpenSealedSecretAsync(sealedVerifier).ConfigureAwait(true)), ct).ConfigureAwait(true); }
        catch (HttpRequestException error) when (error.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.NotFound)
        {
            WarnBrokerSignInRefused(neuron.LoggerRef, error, neuron.KeyFull);
            await ForgetSignInAsync(neuron).ConfigureAwait(true);
            return null;
        }
        catch (HttpRequestException) { return null; }
    }

    public static async Task ForgetSignInAsync(LinearWorkspaceNeuron neuron)
    {
        neuron.StopReminder(LinearWorkspaceNeuron.SignInTimerName);
        var secrets = new Dictionary<string, SealedSecret>(neuron.CurrentSnapshot.Secrets, StringComparer.Ordinal);
        secrets.Remove(LinearWorkspaceNeuron.VerifierSecretName);
        await neuron.SaveStateQuietlyAsync(neuron.CurrentSnapshot with { Secrets = secrets, PendingSignInState = null, PendingSignInExpiresAt = null }).ConfigureAwait(true);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "IntoChat Cloud refused the Linear sign-in of {ConnectionKey}; start it again.")]
    private static partial void WarnBrokerSignInRefused(ILogger logger, Exception error, string connectionKey);
}
