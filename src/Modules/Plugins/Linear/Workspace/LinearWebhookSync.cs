using System.Text.Json;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Runtime.Http.Webhooks;
using IntoChat.OS.Host.Webhooks;
using IntoChat.OS.Modules.Linear.Webhook;

namespace IntoChat.OS.Modules.Linear;

internal static class LinearWebhookSync
{
    public static async Task<WebhookOutcome> AcceptHookAsync(
        LinearWorkspaceNeuron neuron, LinearHookDelivery delivery, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(delivery);
        neuron.RequireOwnBrain();
        neuron.RequireModule("delivers a webhook to");
        if (neuron.CurrentSnapshot.Status != ConnectionStatus.Connected) { return WebhookOutcome.Unknown; }
        if (await neuron.VerifyHookDeliveryAsync(WebhookScheme.Linear, delivery.Hook, delivery.Signature, delivery.Body).ConfigureAwait(true) is { } failed)
        {
            return failed;
        }
        var (receipt, parseOutcome) = ParseDelivery(delivery, neuron.UtcNow());
        if (receipt is null) { return parseOutcome; }
        try { return await AcceptLinearEventAsync(neuron, receipt, cancellationToken).ConfigureAwait(true) ? WebhookOutcome.Accepted : WebhookOutcome.Duplicate; }
        catch (UnauthorizedAccessException) { return WebhookOutcome.Refused; }
    }

    public static async Task<bool> AcceptLinearEventAsync(
        LinearWorkspaceNeuron neuron, LinearWebhookEvent receipt, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        ArgumentException.ThrowIfNullOrWhiteSpace(receipt.Delivery);
        var state = neuron.CurrentSnapshot;
        if (state.Status != ConnectionStatus.Connected) { return false; }
        if (!string.Equals(receipt.OrganizationId, state.OrganizationId, StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException($"The delivery does not address connection linear/{neuron.KeyRef.Connection}.");
        }
        if (neuron.IsProcessed(receipt.Delivery)) { return false; }
        var (known, identifier, teamKey, projectSlug, now) = UpdateKnownForEvent(neuron, state, receipt);
        await neuron.SaveStateQuietlyAsync(state with { KnownIssues = known, ProcessedDeliveries = neuron.ProcessedDeliveriesWith(receipt.Delivery), LastWebhookAt = now }).ConfigureAwait(true);
        await DispatchWebhookToTwinsAsync(neuron, state, receipt, identifier, teamKey, projectSlug, now, ct).ConfigureAwait(true);
        return true;
    }

    public static async Task CatchUpAsync(LinearWorkspaceNeuron neuron, CancellationToken cancellationToken)
    {
        var state = neuron.CurrentSnapshot;
        if (state.Status != ConnectionStatus.Connected || state.OrganizationId.Length == 0) { return; }
        var now = neuron.UtcNow();
        var seeding = state.IssuesSyncedAt is null;
        var issuesSince = state.IssuesSyncedAt ?? now - LinearWorkspaceNeuron.SeedWindow;
        var commentsSince = state.CommentsSyncedAt ?? now;
        var (issues, comments) = await neuron.RunWithCredentialAsync(async (credential, ct) =>
            (await neuron.Api.ListIssuesUpdatedSinceAsync(credential.Value, issuesSince, ct).ConfigureAwait(true),
             seeding ? [] : await neuron.Api.ListCommentsCreatedSinceAsync(credential.Value, commentsSince, ct).ConfigureAwait(true)),
            cancellationToken).ConfigureAwait(true);

        var knownMap = state.KnownIssues.ToDictionary(static r => r.Id, StringComparer.Ordinal);
        var maxUpdatedAt = issues.Length == 0 ? (seeding ? now : issuesSince) : issues.Max(static issue => issue.UpdatedAt);
        var touchedTeams = await SyncIssuesBatchAsync(neuron, state, issues, knownMap, maxUpdatedAt, issuesSince, seeding, cancellationToken).ConfigureAwait(true);
        if (!seeding) { await SyncCommentsBatchAsync(neuron, state, comments, knownMap, cancellationToken).ConfigureAwait(true); }

        LinearIssueRef[] updatedKnown = [.. knownMap.Values];
        var commentsCursor = comments.Length == 0 ? commentsSince : comments.Max(static comment => comment.CreatedAt);
        await neuron.SaveStateQuietlyAsync(state with { KnownIssues = updatedKnown, IssuesSyncedAt = maxUpdatedAt, CommentsSyncedAt = commentsCursor }).ConfigureAwait(true);
        if (touchedTeams.Count == 0) { await SyncUntouchedTeamMetadataAsync(neuron, state, updatedKnown, maxUpdatedAt, cancellationToken).ConfigureAwait(true); }
    }

    private static (LinearWebhookEvent? Receipt, WebhookOutcome ErrorOutcome) ParseDelivery(LinearHookDelivery delivery, DateTimeOffset now)
    {
        try
        {
            using var document = JsonDocument.Parse(delivery.Body, new JsonDocumentOptions { MaxDepth = 32 });
            if (!LinearWebhookPayload.Fresh(document.RootElement, now)) { return (null, WebhookOutcome.Refused); }
            var receipt = LinearWebhookPayload.Parse(delivery.DeliveryId, document.RootElement);
            return (receipt, receipt is null ? WebhookOutcome.Ignored : WebhookOutcome.Accepted);
        }
        catch (JsonException) { return (null, WebhookOutcome.BadRequest); }
    }

    private static (LinearIssueRef[] Known, string? Identifier, string TeamKey, string? ProjectSlug, DateTimeOffset Now) UpdateKnownForEvent(
        LinearWorkspaceNeuron neuron, LinearWorkspaceState state, LinearWebhookEvent receipt)
    {
        var now = neuron.UtcNow();
        var known = state.KnownIssues;
        var existingRef = receipt.IssueId is { Length: > 0 } id ? known.FirstOrDefault(r => string.Equals(r.Id, id, StringComparison.Ordinal)) : null;
        var identifier = !string.IsNullOrWhiteSpace(receipt.Identifier) ? LinearKeys.NormalizeIssueKey(receipt.Identifier!) : existingRef?.Identifier;
        var teamKey = !string.IsNullOrWhiteSpace(receipt.Team) ? LinearKeys.NormalizeTeamKey(receipt.Team!) : existingRef?.TeamKey ?? LinearKeys.TeamKeyFromIdentifier(identifier);
        var projectSlug = !string.IsNullOrWhiteSpace(receipt.Project) ? receipt.Project : existingRef?.Project;
        if (receipt.Type == "Issue" && receipt.IssueId is { Length: > 0 } issueId)
        {
            known = receipt.Action == "remove"
                ? [.. known.Where(r => !string.Equals(r.Id, issueId, StringComparison.Ordinal))]
                : identifier is { Length: > 0 }
                    ? [.. known.Where(r => !string.Equals(r.Id, issueId, StringComparison.Ordinal)).Append(new LinearIssueRef(issueId, identifier, teamKey, projectSlug, receipt.UpdatedAt ?? now))]
                    : known;
        }
        return (known, identifier, teamKey, projectSlug, now);
    }

    private static async Task DispatchWebhookToTwinsAsync(
        LinearWorkspaceNeuron neuron, LinearWorkspaceState state, LinearWebhookEvent receipt,
        string? identifier, string teamKey, string? projectSlug, DateTimeOffset now, CancellationToken ct)
    {
        var issueKey = identifier ?? receipt.IssueId;
        if (issueKey is not { Length: > 0 }) { return; }
        var enriched = identifier is { Length: > 0 } && string.IsNullOrWhiteSpace(receipt.Identifier)
            ? receipt with { Identifier = identifier, Team = receipt.Team ?? teamKey, Project = receipt.Project ?? projectSlug }
            : receipt;
        await neuron.GetSiblingNeuron<ILinearIssueSync>(LinearKeys.IssueId(neuron.NeuronId.Brain, issueKey)).ApplyWebhookEvent(enriched, state.OrganizationId, ct).ConfigureAwait(true);
        var issueTwinState = await neuron.GetSiblingNeuron<ILinearIssue>(LinearKeys.IssueId(neuron.NeuronId.Brain, issueKey)).State(ct).ConfigureAwait(true);
        if (receipt.Type == "Issue" && receipt.Action == "remove")
        {
            await neuron.GetSiblingNeuron<ILinearTeamSync>(LinearKeys.TeamId(neuron.NeuronId.Brain, teamKey)).RemoveIssueSummary(receipt.IssueId ?? issueKey, identifier, webhookAt: now, ct: ct).ConfigureAwait(true);
            if (!string.IsNullOrWhiteSpace(projectSlug)) { await neuron.GetSiblingNeuron<ILinearProjectSync>(LinearKeys.ProjectId(neuron.NeuronId.Brain, projectSlug)).RemoveIssue(receipt.IssueId ?? issueKey, identifier, ct).ConfigureAwait(true); }
            return;
        }
        if (receipt.Type == "Issue")
        {
            var summary = issueTwinState.ToSummary();
            await neuron.GetSiblingNeuron<ILinearTeamSync>(LinearKeys.TeamId(neuron.NeuronId.Brain, teamKey)).RecordIssueSummary(summary, state.OrganizationId, state.OrganizationName, webhookAt: now, ct: ct).ConfigureAwait(true);
            if (!string.IsNullOrWhiteSpace(summary.Project)) { await neuron.GetSiblingNeuron<ILinearProjectSync>(LinearKeys.ProjectId(neuron.NeuronId.Brain, summary.Project!)).UpsertIssue(summary, ct).ConfigureAwait(true); }
            return;
        }
        await neuron.GetSiblingNeuron<ILinearTeamSync>(LinearKeys.TeamId(neuron.NeuronId.Brain, teamKey)).RecordSyncMetadata(state.OrganizationId, state.OrganizationName, webhookAt: now, ct: ct).ConfigureAwait(true);
    }

    private static async Task<HashSet<string>> SyncIssuesBatchAsync(
        LinearWorkspaceNeuron neuron, LinearWorkspaceState state, LinearIssueState[] issues,
        Dictionary<string, LinearIssueRef> knownMap, DateTimeOffset maxUpdatedAt, DateTimeOffset issuesSince, bool seeding, CancellationToken ct)
    {
        var touchedTeams = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var issue in issues.OrderBy(static i => i.UpdatedAt))
        {
            if (knownMap.TryGetValue(issue.Id, out var previous) && previous.UpdatedAt >= issue.UpdatedAt) { continue; }
            var identifier = !string.IsNullOrWhiteSpace(issue.Identifier) ? LinearKeys.NormalizeIssueKey(issue.Identifier) : issue.Id;
            var teamKey = !string.IsNullOrWhiteSpace(issue.Team) ? LinearKeys.NormalizeTeamKey(issue.Team!) : LinearKeys.TeamKeyFromIdentifier(identifier);
            var normalized = issue with { Identifier = identifier, Team = teamKey };
            var isNew = previous is null && normalized.CreatedAt is { } created && created > issuesSince;
            knownMap[normalized.Id] = new LinearIssueRef(normalized.Id, identifier, teamKey, normalized.Project, normalized.UpdatedAt);
            touchedTeams.Add(teamKey);
            await neuron.GetSiblingNeuron<ILinearIssueSync>(LinearKeys.IssueId(neuron.NeuronId.Brain, identifier)).ApplySyncedIssue(normalized, state.OrganizationId, isNew, emitSignal: !seeding, ct).ConfigureAwait(true);
            var summary = normalized.ToSummary();
            await neuron.GetSiblingNeuron<ILinearTeamSync>(LinearKeys.TeamId(neuron.NeuronId.Brain, teamKey)).RecordIssueSummary(summary, state.OrganizationId, state.OrganizationName, syncedAt: maxUpdatedAt, ct: ct).ConfigureAwait(true);
            if (!string.IsNullOrWhiteSpace(summary.Project)) { await neuron.GetSiblingNeuron<ILinearProjectSync>(LinearKeys.ProjectId(neuron.NeuronId.Brain, summary.Project!)).UpsertIssue(summary, ct).ConfigureAwait(true); }
        }
        return touchedTeams;
    }

    private static async Task SyncCommentsBatchAsync(
        LinearWorkspaceNeuron neuron, LinearWorkspaceState state, LinearComment[] comments, Dictionary<string, LinearIssueRef> knownMap, CancellationToken ct)
    {
        foreach (var comment in comments.OrderBy(static c => c.CreatedAt))
        {
            var issueKey = !string.IsNullOrWhiteSpace(comment.Identifier) ? LinearKeys.NormalizeIssueKey(comment.Identifier)
                : knownMap.TryGetValue(comment.IssueId, out var knownRef) ? knownRef.Identifier : comment.IssueId;
            var entry = new LinearCommentEntry { Id = comment.Id, Author = comment.Author, Body = comment.Body, Url = comment.Url, CreatedAt = comment.CreatedAt };
            await neuron.GetSiblingNeuron<ILinearIssueSync>(LinearKeys.IssueId(neuron.NeuronId.Brain, issueKey)).ApplySyncedComment(entry, state.OrganizationId, emitSignal: true, ct).ConfigureAwait(true);
        }
    }

    private static async Task SyncUntouchedTeamMetadataAsync(
        LinearWorkspaceNeuron neuron, LinearWorkspaceState state, LinearIssueRef[] known, DateTimeOffset issuesCursor, CancellationToken ct)
    {
        foreach (var knownTeam in known.Select(static r => r.TeamKey).Where(static k => !string.IsNullOrWhiteSpace(k)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            await neuron.GetSiblingNeuron<ILinearTeamSync>(LinearKeys.TeamId(neuron.NeuronId.Brain, knownTeam))
                .RecordSyncMetadata(state.OrganizationId, state.OrganizationName, syncedAt: issuesCursor, ct: ct).ConfigureAwait(true);
        }
    }
}
