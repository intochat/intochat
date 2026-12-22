using IntoChat.OS.Capabilities.Connections;
using IntoChat.OS.Capabilities.Connections.Integrations;
using IntoChat.OS.Capabilities.Secrets;
using IntoChat.OS.Modules.Hooks;
using IntoChat.OS.Modules.Integrations;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Linear;

internal static partial class LinearRevokeCoordinator
{
    public static async Task DisconnectAsync(LinearWorkspaceNeuron neuron)
    {
        neuron.StopReminder(LinearWorkspaceNeuron.SignInTimerName);
        if (neuron.CurrentSnapshot.WebhookId is { } webhookId)
        {
            try
            {
                await neuron.RunWithCredentialAsync<bool>(async (credential, ct) =>
                { await neuron.Api.DeleteWebhookAsync(credential.Value, webhookId, ct).ConfigureAwait(true); return true; }, CancellationToken.None).ConfigureAwait(true);
            }
            catch (Exception error) when (error is not OperationCanceledException) { WarnWebhookDeleteFailed(neuron.LoggerRef, error, neuron.KeyFull); }
        }
        await neuron.ForgetRegisteredHookAsync().ConfigureAwait(true);
        await neuron.McpBinding.ReleaseAsync(neuron.NeuronId.Brain, neuron.KeyRef.Connection, neuron.GetCatalog, neuron.GetSiblingNeuron<IConnection>, neuron.RebindConnectionAsync, neuron.LoggerRef).ConfigureAwait(true);
        await SaveDisconnectedSnapshotAsync(neuron).ConfigureAwait(true);
        if (neuron.CurrentSnapshot.PendingRevokes.Length > 0) { await RetryAsync(neuron).ConfigureAwait(true); }
    }

    public static async Task RetryAsync(LinearWorkspaceNeuron neuron)
    {
        var left = new List<PendingRevoke>();
        foreach (var held in neuron.CurrentSnapshot.PendingRevokes)
        {
            if (held.Stopped) { left.Add(held); continue; }
            await ProcessPendingRevokeAsync(neuron, held, left).ConfigureAwait(true);
        }
        var retrying = left.Where(static p => !p.Stopped).ToArray();
        await neuron.SaveStateQuietlyAsync(neuron.CurrentSnapshot with { PendingRevokes = [.. left] }).ConfigureAwait(true);
        await (retrying.Length > 0
            ? LinearHookKeys.Owners.AddAsync(neuron.Services, ILinearHookIndex.RevokesKey, neuron.KeyFull)
            : LinearHookKeys.Owners.RemoveAsync(neuron.Services, ILinearHookIndex.RevokesKey, neuron.KeyFull)).ConfigureAwait(true);
        if (retrying.Length == 0) { neuron.StopReminder(LinearWorkspaceNeuron.RevokeReminderName); return; }
        var after = LinearWorkspaceNeuron.RevokeRetryAfter(retrying.Min(static p => p.Attempts));
        WarnRevokeDeferred(neuron.LoggerRef, retrying.Length, neuron.KeyFull, after);
        await neuron.StartReminderAsync(LinearWorkspaceNeuron.RevokeReminderName, after, after).ConfigureAwait(true);
    }

    private static async Task SaveDisconnectedSnapshotAsync(LinearWorkspaceNeuron neuron)
    {
        var state = neuron.CurrentSnapshot;
        var access = state.Secrets.GetValueOrDefault(LinearWorkspaceNeuron.AccessSecret);
        var refresh = state.Secrets.GetValueOrDefault(LinearWorkspaceNeuron.RefreshSecret);
        var secrets = new Dictionary<string, SealedSecret>(state.Secrets, StringComparer.Ordinal);
        secrets.Remove(HookedConnectionNeuron<LinearWorkspaceState>.HookSecretName);
        var oauth = string.Equals(state.AuthMethodId, "oauth", StringComparison.Ordinal) && access is not null;
        await neuron.SaveStateQuietlyAsync(state with
        {
            Secrets = secrets,
            HookId = null,
            HookUrl = null,
            WebhookId = null,
            BrokeredGrant = false,
            PendingRevokes = oauth ? [.. state.PendingRevokes, new PendingRevoke(access!, refresh, state.BrokeredGrant, 0, neuron.UtcNow(), Workspace: state.OrganizationName)] : state.PendingRevokes,
        }).ConfigureAwait(true);
    }

    private static async Task ProcessPendingRevokeAsync(LinearWorkspaceNeuron neuron, PendingRevoke pending, List<PendingRevoke> left)
    {
        var result = await RevokeOneAsync(neuron, pending).ConfigureAwait(true);
        if (result.RefreshRevoked) { pending = pending with { Refresh = null }; }
        switch (result.Outcome)
        {
            case LinearRevocation.Revoked:
                InfoGrantRevoked(neuron.LoggerRef, neuron.KeyFull);
                break;
            case LinearRevocation.NotGrantOwner:
                WarnNotGrantOwner(neuron.LoggerRef, neuron.KeyFull);
                left.Add(pending with { Stopped = true, NoClient = false });
                break;
            default:
                left.Add(pending with { Attempts = pending.Attempts + 1, NoClient = result.Outcome == LinearRevocation.NoClient });
                break;
        }
    }

    private static async Task<LinearRevokeResult> RevokeOneAsync(LinearWorkspaceNeuron neuron, PendingRevoke pending)
    {
        var refreshRevoked = false;
        try
        {
            var access = await neuron.OpenSealedSecretAsync(pending.Access).ConfigureAwait(true);
            var refresh = pending.Refresh is { } sealedRefresh ? await neuron.OpenSealedSecretAsync(sealedRefresh).ConfigureAwait(true) : null;
            if (pending.Brokered) { return await RevokeBrokeredAsync(neuron, pending, access, refresh).ConfigureAwait(true); }
            if (await ReadClientAsync(neuron).ConfigureAwait(true) is not { } client)
            { WarnMissingClientId(neuron.LoggerRef, neuron.KeyFull); return new(LinearRevocation.NoClient, false); }
            return await neuron.Api.RevokeAsync(client.Id, client.Secret, access, refresh, () => ForgetRefreshAsync(neuron, pending), CancellationToken.None).ConfigureAwait(true);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        { WarnRevokeFailed(neuron.LoggerRef, error, neuron.KeyFull); return new(LinearRevocation.Failed, refreshRevoked); }
    }

    private static async Task<LinearRevokeResult> RevokeBrokeredAsync(LinearWorkspaceNeuron neuron, PendingRevoke pending, string access, string? refresh)
    {
        if (neuron.Broker is not { } broker || !await broker.IsAvailableAsync().ConfigureAwait(true)) { return new(LinearRevocation.Failed, false); }
        var refreshRevoked = false;
        if (refresh is { Length: > 0 })
        {
            var refreshed = await broker.RevokeTokenAsync(LinearHosting.ManifestName, new BrokerTokenRevokeRequest(refresh, "refresh_token")).ConfigureAwait(true);
            if (refreshed != BrokerRevocation.Revoked) { return new(MapOutcome(refreshed), false); }
            await ForgetRefreshAsync(neuron, pending).ConfigureAwait(true);
            refreshRevoked = true;
        }
        return new(MapOutcome(await broker.RevokeTokenAsync(LinearHosting.ManifestName, new BrokerTokenRevokeRequest(access, "access_token")).ConfigureAwait(true)), refreshRevoked);
    }

    private static async Task ForgetRefreshAsync(LinearWorkspaceNeuron neuron, PendingRevoke pending)
    {
        var index = Array.IndexOf(neuron.CurrentSnapshot.PendingRevokes, pending);
        if (index < 0) { return; }
        PendingRevoke[] revokes = [.. neuron.CurrentSnapshot.PendingRevokes];
        revokes[index] = pending with { Refresh = null };
        await neuron.SaveStateQuietlyAsync(neuron.CurrentSnapshot with { PendingRevokes = revokes }).ConfigureAwait(true);
    }

    private static LinearRevocation MapOutcome(BrokerRevocation answer) => answer switch
    {
        BrokerRevocation.Revoked => LinearRevocation.Revoked,
        BrokerRevocation.NotGrantOwner => LinearRevocation.NotGrantOwner,
        _ => LinearRevocation.Failed,
    };

    private static async Task<(string Id, string? Secret)?> ReadClientAsync(LinearWorkspaceNeuron neuron)
    {
        if (neuron.Services?.GetService(typeof(IModuleIntegrations<IntoChat.OS.Modules.Plugins.PluginsModule>)) is not IModuleIntegrations<IntoChat.OS.Modules.Plugins.PluginsModule> integrations) { return null; }
        var snapshot = await integrations.Get(LinearHosting.ManifestName).ReadAsync().ConfigureAwait(true);
        if (!snapshot.Settings.TryGetValue(LinearHosting.ClientIdField, out var id) || string.IsNullOrWhiteSpace(id)) { return null; }
        var released = snapshot.Status == IntegrationStatus.Ready ? await integrations.Get(LinearHosting.ManifestName).ReleaseAsync().ConfigureAwait(true) : null;
        string? secret = released is not null && released.Values.TryGetValue(LinearHosting.ClientSecretField, out var s) && !string.IsNullOrWhiteSpace(s) ? s : null;
        return (id, secret);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Deleting the Linear webhook of {ConnectionKey} failed; the hooks route no longer knows it.")]
    private static partial void WarnWebhookDeleteFailed(ILogger logger, Exception error, string connectionKey);

    [LoggerMessage(Level = LogLevel.Information, Message = "Linear revoked a grant of the disconnected workspace {ConnectionKey}.")]
    private static partial void InfoGrantRevoked(ILogger logger, string connectionKey);

    [LoggerMessage(Level = LogLevel.Warning, Message = "IntoChat Cloud holds no binding of a grant of {ConnectionKey} to this brain and will not revoke it.")]
    private static partial void WarnNotGrantOwner(ILogger logger, string connectionKey);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Linear has not revoked {Count} grant(s) of {ConnectionKey} yet; retrying in {After}.")]
    private static partial void WarnRevokeDeferred(ILogger logger, int count, string connectionKey, TimeSpan after);

    [LoggerMessage(Level = LogLevel.Warning, Message = "No Linear client id is configured, so the grant of {ConnectionKey} cannot be revoked yet.")]
    private static partial void WarnMissingClientId(ILogger logger, string connectionKey);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Revoking a Linear grant of {ConnectionKey} failed.")]
    private static partial void WarnRevokeFailed(ILogger logger, Exception error, string connectionKey);
}
