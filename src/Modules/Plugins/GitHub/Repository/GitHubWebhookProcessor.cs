using System.Security.Cryptography;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Capabilities.Connections;
using IntoChat.OS.Host.Webhooks;
using IntoChat.OS.Modules.Microsoft.GitHub.Webhook;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Microsoft.GitHub;

internal interface IGitHubConnectionHost
{
    GitHubRepository Repository { get; }
    GitHubRepositoryState Snapshot { get; }
    string FullKey { get; }
    string RepositoryFact { get; }
    (string Brain, string Connector, string Connection) Key { get; }
    NeuronId Id { get; }
    IBrain Brain { get; }
    IServiceProvider? ServiceProvider { get; }
    ILogger Logger { get; }
    TimeProvider Time { get; }
    bool IsPatAuth { get; }
    bool IsDirectAuth { get; }
    Task SaveQuietlyAsync(GitHubRepositoryState next);
    Task MarkFailingAsync(string reason);
    Task RevokeConnectionAsync(string reason);
    bool IsDeliveryProcessed(string deliveryId);
    string[] AddProcessedDelivery(string deliveryId);
    Task<WebhookOutcome?> VerifyIncomingHookAsync(string hook, string? signature, byte[] body);
    Task<T> ExecuteWithAuthAsync<T>(Func<GitHubRepository, CancellationToken, Task<T>> action, CancellationToken ct);
    Task<T> UseConnectionCredentialAsync<T>(Func<Credential, CancellationToken, Task<T>> action, CancellationToken ct);
    Task<string> OpenConnectionHookSecretAsync();
    Task ForgetConnectionHookAsync();
    Task RebindSiblingAsync(NeuronId sibling);
}

internal sealed partial class GitHubWebhookProcessor(IGitHubConnectionHost host, IGitHubRepositorySource source)
{
    private const string RevokedDetail = "GitHub revoked access to the repository. Reconnect GitHub.";

    public async Task<bool> AcceptRepositoryEventAsync(RepositoryEvent receipt, CancellationToken cancellationToken)
    {
        if (host.Snapshot.Status != ConnectionStatus.Connected) { return false; }
        ValidateTargetAddress(receipt);
        if (host.IsDeliveryProcessed(receipt.DeliveryId)) { return false; }
        var deliveries = host.AddProcessedDelivery(receipt.DeliveryId);
        if (receipt.Action == "revoked")
        {
            await host.SaveQuietlyAsync(host.Snapshot with { ProcessedDeliveries = deliveries, LastWebhookAt = host.Time.GetUtcNow() }).ConfigureAwait(true);
            await host.RevokeConnectionAsync(RevokedDetail).ConfigureAwait(true);
            return true;
        }

        try { await ApplyAsync(receipt.Number, receipt, deliveries, host.Time.GetUtcNow(), cancellationToken).ConfigureAwait(true); }
        catch (GitHubAccessDeniedException error)
        {
            await host.SaveQuietlyAsync(host.Snapshot with { ProcessedDeliveries = deliveries }).ConfigureAwait(true);
            await host.MarkFailingAsync(error.Message).ConfigureAwait(true);
        }

        return true;
    }

    private void ValidateTargetAddress(RepositoryEvent receipt)
    {
        if ((!host.IsDirectAuth && receipt.Installation != host.Snapshot.InstallationId)
            || (receipt.Repository is { } repository && repository != host.Snapshot.RepositoryId)
            || (host.IsDirectAuth && receipt.Repository is null && receipt.Event != "ping")
            || (!host.IsDirectAuth && receipt.App is { } app && app != host.Snapshot.AppId))
        {
            throw new UnauthorizedAccessException($"The delivery does not address connection github/{host.Key.Connection}.");
        }
    }

    public async Task<WebhookOutcome> AcceptHookAsync(GitHubHookDelivery delivery, CancellationToken cancellationToken)
    {
        var lifecycle = delivery.Forwarded && delivery.Event == "installation";
        if (host.Snapshot.Status != ConnectionStatus.Connected && !lifecycle) { return WebhookOutcome.Unknown; }
        if (!delivery.Forwarded && await host.VerifyIncomingHookAsync(delivery.Hook, delivery.Signature, delivery.Body).ConfigureAwait(true) is { } failed)
        {
            return failed;
        }

        if (host.IsDeliveryProcessed(delivery.DeliveryId)) { return WebhookOutcome.Duplicate; }
        JsonDocument document;
        try { document = JsonDocument.Parse(delivery.Body, new JsonDocumentOptions { MaxDepth = 32 }); }
        catch (JsonException) { return WebhookOutcome.BadRequest; }

        using (document)
        {
            return await ProcessHookDocumentAsync(delivery, document.RootElement, cancellationToken).ConfigureAwait(true);
        }
    }

    private async Task<WebhookOutcome> ProcessHookDocumentAsync(GitHubHookDelivery delivery, JsonElement payload, CancellationToken cancellationToken)
    {
        if (delivery.Forwarded && delivery.Event == "installation")
        {
            return await AcceptInstallationLifecycleAsync(delivery.DeliveryId, payload).ConfigureAwait(true);
        }

        if (GitHubHookReceiver.RejectCheckPayloadWithInvalidHeadSha(payload, delivery.Event)) { return WebhookOutcome.BadRequest; }
        var classification = GitHubWebhookHandler.Classify(host.Repository, payload, delivery.Event);
        if (classification.Failure is { } failure) { return failure; }
        var receipt = GitHubWebhookHandler.ToEvent(
            delivery.DeliveryId, classification, payload, Convert.ToHexStringLower(SHA256.HashData(delivery.Body)),
            GitHubWebhookHandler.Number(payload, "installation", "id"), GitHubWebhookHandler.Number(payload, "repository", "id"), app: null);
        try { return await AcceptRepositoryEventAsync(receipt, cancellationToken).ConfigureAwait(true) ? WebhookOutcome.Accepted : WebhookOutcome.Duplicate; }
        catch (UnauthorizedAccessException) { return WebhookOutcome.Refused; }
    }

    private async Task<WebhookOutcome> AcceptInstallationLifecycleAsync(string deliveryId, JsonElement payload)
    {
        if (host.Snapshot.BrokerInstallationId is not { } installation || GitHubWebhookHandler.Number(payload, "installation", "id") != installation)
        {
            return WebhookOutcome.Ignored;
        }

        var deliveries = host.AddProcessedDelivery(deliveryId);
        switch (GitHubWebhookHandler.String(payload, "action"))
        {
            case "deleted" or "suspend":
                await host.SaveQuietlyAsync(host.Snapshot with { ProcessedDeliveries = deliveries, LastWebhookAt = host.Time.GetUtcNow() }).ConfigureAwait(true);
                await host.RevokeConnectionAsync(RevokedDetail).ConfigureAwait(true);
                return WebhookOutcome.Accepted;
            case "unsuspend":
                await host.SaveQuietlyAsync(host.Snapshot with { ProcessedDeliveries = deliveries, LastWebhookAt = host.Time.GetUtcNow() }).ConfigureAwait(true);
                return WebhookOutcome.Accepted;
            default:
                return WebhookOutcome.Ignored;
        }
    }

    public async Task ReconcileOnceAsync(CancellationToken cancellationToken)
    {
        if (host.Snapshot.Status != ConnectionStatus.Connected || host.Snapshot.RepositoryId <= 0) { return; }
        try
        {
            var issues = await host.ExecuteWithAuthAsync((repo, ct) => source.ListOpenIssuesAsync(repo, null, null, ct), cancellationToken).ConfigureAwait(true);
            var prs = await host.ExecuteWithAuthAsync((repo, ct) => source.ListOpenPullRequestsAsync(repo, null, ct), cancellationToken).ConfigureAwait(true);
            await host.SaveQuietlyAsync(host.Snapshot with { PullRequests = prs }).ConfigureAwait(true);
            await host.Brain.Get<IGitHubRepoSync>(host.RepositoryFact).ReconcileSummaries(issues, prs, host.Snapshot.LastWebhookAt, cancellationToken).ConfigureAwait(true);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            WarnReconcileFailed(host.Logger, error, host.FullKey);
        }
    }

    private async Task ApplyAsync(int? number, RepositoryEvent? trigger, string[] deliveries, DateTimeOffset? webhookAt, CancellationToken cancellationToken)
    {
        if (trigger?.Event is "issues" or "issue_comment")
        {
            await ApplyIssueEventAsync(trigger, deliveries, webhookAt, cancellationToken).ConfigureAwait(true);
            return;
        }

        if (trigger?.Event == "ping")
        {
            await host.SaveQuietlyAsync(host.Snapshot with { ProcessedDeliveries = deliveries, LastWebhookAt = webhookAt ?? host.Snapshot.LastWebhookAt }).ConfigureAwait(true);
            return;
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(90));
        var fetched = await FetchTargetedPullRequestsAsync(number, deadline.Token).ConfigureAwait(true);
        var updatedPrs = host.Snapshot.PullRequests.ToDictionary(static p => p.Number);
        foreach (var pr in fetched)
        {
            var previous = updatedPrs.GetValueOrDefault(pr.Number);
            var summary = pr.ToSummary();
            if (pr.IsOpen) { updatedPrs[pr.Number] = summary; } else { updatedPrs.Remove(pr.Number); }
            await GitHubTwinSyncAdapter.SyncPullRequestTwinAsync(host.Brain, host.RepositoryFact, host.Snapshot.RepositoryId, host.Time.GetUtcNow(), pr, previous, trigger, cancellationToken).ConfigureAwait(true);
            await host.Brain.Get<IGitHubRepoSync>(host.RepositoryFact).UpsertPrSummary(summary, cancellationToken).ConfigureAwait(true);
        }

        await host.SaveQuietlyAsync(host.Snapshot with { PullRequests = [.. updatedPrs.Values.OrderBy(static p => p.Number)], ProcessedDeliveries = deliveries, LastWebhookAt = webhookAt ?? host.Snapshot.LastWebhookAt }).ConfigureAwait(true);
    }

    private async Task ApplyIssueEventAsync(RepositoryEvent trigger, string[] deliveries, DateTimeOffset? webhookAt, CancellationToken cancellationToken)
    {
        if (trigger.Number is not { } issueNumber || issueNumber <= 0)
        {
            await host.SaveQuietlyAsync(host.Snapshot with { ProcessedDeliveries = deliveries, LastWebhookAt = webhookAt ?? host.Snapshot.LastWebhookAt }).ConfigureAwait(true);
            return;
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(60));
        var issue = await host.ExecuteWithAuthAsync((repo, ct) => source.GetIssueAsync(repo, issueNumber, ct), deadline.Token).ConfigureAwait(true);
        if (issue.RepositoryId != host.Snapshot.RepositoryId)
        {
            await host.SaveQuietlyAsync(host.Snapshot with { ProcessedDeliveries = deliveries }).ConfigureAwait(true);
            await host.MarkFailingAsync("Observed evidence belongs to a different repository.").ConfigureAwait(true);
            return;
        }

        var (action, eventId, comment) = GitHubTwinSyncAdapter.ClassifyIssueWebhook(issue, trigger, host.RepositoryFact, host.Snapshot.RepositoryId, host.Time.GetUtcNow());
        var sync = host.Brain.Get<IGitHubIssueSync>(GitHubIssueKey.Of(host.RepositoryFact, issueNumber));
        await sync.ApplyInbound(issue, eventId, action, trigger.Actor ?? trigger.CommentAuthor ?? "", comment,
            !string.IsNullOrWhiteSpace(trigger.Label) ? [trigger.Label!] : null, trigger.Action == "unlabeled" ? trigger.Label : null, cancellationToken).ConfigureAwait(true);
        await host.SaveQuietlyAsync(host.Snapshot with { ProcessedDeliveries = deliveries, LastWebhookAt = webhookAt ?? host.Snapshot.LastWebhookAt }).ConfigureAwait(true);
        await host.Brain.Get<IGitHubRepoSync>(host.RepositoryFact).UpsertIssueSummary(issue.ToSummary(), cancellationToken).ConfigureAwait(true);
    }

    private Task<IReadOnlyList<GitHubPrState>> FetchTargetedPullRequestsAsync(int? number, CancellationToken token)
        => host.ExecuteWithAuthAsync<IReadOnlyList<GitHubPrState>>(async (repository, ct) =>
        {
            if (number is { } selected) { return [await source.GetPullRequestAsync(repository, selected, ct).ConfigureAwait(true)]; }
            var open = await source.ListOpenPullRequestsAsync(repository, null, ct).ConfigureAwait(true);
            var numbers = open.Select(static p => p.Number).Concat(host.Snapshot.PullRequests.Where(static p => p.IsOpen).Select(static p => p.Number)).Distinct().ToArray();
            var states = new List<GitHubPrState>(numbers.Length);
            foreach (var prNumber in numbers) { states.Add(await source.GetPullRequestAsync(repository, prNumber, ct).ConfigureAwait(true)); }
            return states;
        }, token);

    [LoggerMessage(Level = LogLevel.Warning, Message = "GitHub catch-up reconcile failed for {ConnectionKey}.")]
    private static partial void WarnReconcileFailed(ILogger logger, Exception exception, string connectionKey);
}
