using System.Security.Cryptography;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Compute;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Catalog;
using DigitalBrain.Capabilities.Connections.Requests;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Modules.Plugins;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.Google.Gmail;

internal static class GmailGrantManager
{
    public static async Task<IGmail?> TryResolveMailboxConnectionAsync(
        INeuronContext context, IBrain brain, BrainId brainId, string rawKey, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var mailbox = rawKey.Trim().ToLowerInvariant();
        if (context.ClassOf(GmailMailboxIndex.Type) is not null)
        {
            var indexedKeys = await brain.Get<IGmailMailboxIndex>(IGmailMailboxIndex.MailboxRelativeKey(mailbox)).Read().ConfigureAwait(true);
            if (indexedKeys.Length > 0) { return brain.Get<IGmail>(StripBrainPrefix(brainId, indexedKeys[0])); }
        }

        if (context.ClassOf(IConnectionCatalog.TypeName) is not null)
        {
            var connections = await brain.Get<IConnectionRequests>().ListConnections().ConfigureAwait(true);
            var matched = connections.FirstOrDefault(c => string.Equals(c.Kind, GmailModule.Gmail.Id, StringComparison.OrdinalIgnoreCase)
                && string.Equals(c.Account, mailbox, StringComparison.OrdinalIgnoreCase));
            if (matched is not null) { return brain.Get<IGmail>(StripBrainPrefix(brainId, matched.Neuron)); }
        }

        return null;
    }

    public static async Task UpdateMailboxIndexAsync(
        bool isMailboxTwinKey, INeuronContext context, IBrain brain, string neuronKey, string? previousMailbox, string? nextMailbox)
    {
        if (isMailboxTwinKey || context.ClassOf(GmailMailboxIndex.Type) is null) { return; }
        var prev = string.IsNullOrWhiteSpace(previousMailbox) ? null : previousMailbox.Trim().ToLowerInvariant();
        var next = string.IsNullOrWhiteSpace(nextMailbox) ? null : nextMailbox.Trim().ToLowerInvariant();
        if (prev is not null && !string.Equals(prev, next, StringComparison.Ordinal))
        { await brain.Get<IGmailMailboxIndex>(IGmailMailboxIndex.MailboxRelativeKey(prev)).Remove(neuronKey).ConfigureAwait(true); }
        if (next is not null)
        { await brain.Get<IGmailMailboxIndex>(IGmailMailboxIndex.MailboxRelativeKey(next)).Add(neuronKey).ConfigureAwait(true); }
    }

    public static async Task PrepareGrantBindingAsync(
        GmailState snapshot, bool isMailboxTwinKey, INeuronContext context, IBrain brain, string neuronKey,
        Func<GmailState, Task> saveQuietly, string mailbox, string authMethodId, string? historyId)
    {
        var previousMailbox = snapshot.BoundMailbox;
        if (authMethodId == "google-oauth-compose" && previousMailbox is { } previous && !string.Equals(previous, mailbox, StringComparison.OrdinalIgnoreCase))
        { throw new GmailUnavailableException("Compose consent must use the mailbox already selected by this connection."); }
        var nextGen = checked(snapshot.GrantGeneration + 1);
        await saveQuietly(snapshot with
        {
            GrantGeneration = nextGen,
            BoundMailbox = mailbox,
            Account = mailbox,
            PageTokenKey = RandomNumberGenerator.GetBytes(32),
            DraftPreviews = [],
            History = historyId is not null ? new(mailbox, nextGen, historyId, null, null, false, null) : snapshot.History,
            Watch = null,
        }).ConfigureAwait(true);
        await UpdateMailboxIndexAsync(isMailboxTwinKey, context, brain, neuronKey, previousMailbox, mailbox).ConfigureAwait(true);
    }

    public static async Task EnsureGrantBindingAsync(
        GmailState snapshot, bool isMailboxTwinKey, INeuronContext context, IBrain brain, string neuronKey,
        Func<Action<GmailState>, Task> saveStateAsync, TimeProvider clock, bool recoveredDrafts, Action markDraftsRecovered)
    {
        if (snapshot.Status != ConnectionStatus.Disconnected && snapshot.Secrets.Count > 0 && snapshot.Account is { } mailbox)
        {
            if (snapshot.GrantGeneration == 0 || snapshot.PageTokenKey.Length != 32 || !string.Equals(snapshot.BoundMailbox, mailbox, StringComparison.OrdinalIgnoreCase))
            {
                var previousMailbox = snapshot.BoundMailbox;
                await saveStateAsync(next => { next.GrantGeneration = checked(next.GrantGeneration + 1); next.BoundMailbox = mailbox; next.PageTokenKey = RandomNumberGenerator.GetBytes(32); next.DraftPreviews = []; }).ConfigureAwait(true);
                await UpdateMailboxIndexAsync(isMailboxTwinKey, context, brain, neuronKey, previousMailbox, mailbox).ConfigureAwait(true);
            }
            else { await UpdateMailboxIndexAsync(isMailboxTwinKey, context, brain, neuronKey, null, mailbox).ConfigureAwait(true); }
        }
        if (!recoveredDrafts)
        {
            var now = clock.GetUtcNow();
            if (snapshot.DraftOperations.Any(static op => op.Value.Status == GmailDraftOperationStatus.Pending))
            {
                await saveStateAsync(next => next.DraftOperations = [.. next.DraftOperations.Select(op => op.Value.Status == GmailDraftOperationStatus.Pending
                    ? op with { Value = op.Value with { Status = GmailDraftOperationStatus.Unknown, Failure = GmailFailureMapper.Failure("outcome_unknown"), UpdatedAt = now, RetainUntil = null } } : op)]).ConfigureAwait(true);
            }
            markDraftsRecovered();
        }
    }

    public static string SerializeCallerScope(Caller caller) => JsonSerializer.Serialize(
        new[] { CallerRules.ActsFor(caller), CallerRules.IsApp(caller, out var app) ? app : null, caller.For?.Principal },
        PluginsPascalJsonContext.Default.StringArray);

    public static async Task<string?> VerifiedOwnerAccountAsync(IServiceProvider? services, string brain)
        => services?.GetService<IIdentityClient>() is { } identity ? (await BrainOwners.VerifiedOwnerAsync(identity, brain).ConfigureAwait(true))?.AccountId : null;

    public static IDisposable EnterGoogleTrace(string brainId, string fullKey, string payer)
    {
        var trace = TraceContext.Current;
        if (trace is not null && (trace.BrainId != brainId || trace.PayerAccountId != payer))
        { throw new UnauthorizedAccessException("The Gmail invocation trace does not belong to the trusted caller."); }
        return TraceContext.Enter(trace ?? TraceContext.Begin(payer, brainId, TraceContext.OriginOf(brainId, fullKey)));
    }

    public static GmailFailure? GrantFailure(GmailState snapshot, bool grantAcceptancePending, bool isGrantReady, bool compose)
    {
        if (grantAcceptancePending) { return GmailFailureMapper.Failure("provider_unavailable"); }
        if (!isGrantReady) { return GmailFailureMapper.Failure("connection_required"); }
        var scopes = snapshot.Scopes.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (!scopes.Contains(GmailScopes.Read, StringComparer.Ordinal)
            || (compose && !scopes.Contains("https://www.googleapis.com/auth/gmail.compose", StringComparer.Ordinal)))
        { return GmailFailureMapper.Failure("reconsent_required"); }
        return null;
    }

    private static string StripBrainPrefix(BrainId brainId, string fullOrRelativeKey)
    {
        var prefix = brainId.Value + "/";
        return fullOrRelativeKey.StartsWith(prefix, StringComparison.Ordinal) && fullOrRelativeKey.Length > prefix.Length
            ? fullOrRelativeKey[prefix.Length..]
            : fullOrRelativeKey;
    }
}
