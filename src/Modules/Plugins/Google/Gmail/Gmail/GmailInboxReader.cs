using DigitalBrain.Capabilities.Compute;
using MimeKit;

namespace IntoChat.OS.Modules.Google.Gmail;

internal sealed class GmailInboxReader(IGmailNeuronContext context)
{
    public async Task<GmailInboxResult> ReadInboxAsync(GmailInboxRequest request, CancellationToken ct)
    {
        _ = context.RequireCaller();
        ct.ThrowIfCancellationRequested();
        if (GmailValidation.Validate(request) is { } invalid) { return GmailInboxResult.FromFailure(invalid); }
        await context.EnsureGrantBindingAsync().ConfigureAwait(true);
        if (context.GrantFailure(false) is { } unavailable) { return GmailInboxResult.FromFailure(unavailable); }

        var state = context.Snapshot;
        string? pageToken = null;
        if (request.PageToken is not null && !GmailPageTokens.TryRead(request.PageToken, context.FullKey,
            state.BoundMailbox!, state.GrantGeneration, state.PageTokenKey, out pageToken))
        {
            return GmailInboxResult.FromFailure(new("invalid_input", "The continuation does not belong to this mailbox grant.", [new("pageToken", "invalid", "Read a fresh inbox page.")]));
        }

        using var trace = context.EnterGoogleTrace(await context.PayerAccountAsync().ConfigureAwait(true));
        var call = context.NewCallContext();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30), context.Clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, deadline.Token);
        return await FetchInboxPageAsync(request.PageSize, pageToken, call, deadline, ct, linked.Token).ConfigureAwait(true);
    }

    private async Task<GmailInboxResult> FetchInboxPageAsync(
        int pageSize, string? pageToken, GoogleCallContext call, CancellationTokenSource deadline, CancellationToken outerCt, CancellationToken linkedCt)
    {
        try
        {
            return await context.UseCredentialAsync(async (credential, cancellation) =>
            {
                var gmailApi = context.Api;
                var listed = await gmailApi.ListMessagesAsync(credential.Value, call, pageSize, pageToken, cancellation).ConfigureAwait(true);
                if (listed.Failure is { } fail) { return GmailInboxResult.FromFailure(GmailFailureMapper.ProviderFailure(fail)); }
                var page = listed.Value!;
                var (messages, missing, hydrateFailure) = await HydrateSummariesAsync(gmailApi, credential.Value, call, page.Messages, cancellation).ConfigureAwait(true);
                if (hydrateFailure is not null) { return GmailInboxResult.FromFailure(hydrateFailure); }
                var current = context.Snapshot;
                var next = page.NextPageToken is null ? null : GmailPageTokens.Write(page.NextPageToken, context.FullKey, current.BoundMailbox!, current.GrantGeneration, current.PageTokenKey);
                return GmailInboxResult.FromValue(new([.. messages], next, [.. missing]));
            }, linkedCt).ConfigureAwait(true);
        }
        catch (OperationCanceledException) when (!outerCt.IsCancellationRequested && deadline.IsCancellationRequested)
        { return GmailInboxResult.FromFailure(GmailFailureMapper.Failure("provider_unavailable")); }
        catch (BudgetExhaustedException) { return GmailInboxResult.FromFailure(GmailFailureMapper.Failure("budget_exhausted")); }
        catch (InvalidDataException) { return GmailInboxResult.FromFailure(GmailFailureMapper.Failure("provider_unavailable")); }
        catch (GmailCredentialException error) { return GmailInboxResult.FromFailure(GmailFailureMapper.Failure(error.Code)); }
    }

    private static async Task<(List<GmailMessageSummary> Messages, List<string> Missing, GmailFailure? Failure)> HydrateSummariesAsync(
        IGmailApi gmailApi, string token, GoogleCallContext call, GoogleMessageReference[] refs, CancellationToken cancellation)
    {
        var messages = new List<GmailMessageSummary>();
        var missing = new List<string>();
        foreach (var batch in refs.Chunk(4))
        {
            var hydrated = await Task.WhenAll(batch.Select(m => gmailApi.ReadMetadataAsync(token, call, m.Id, cancellation))).ConfigureAwait(true);
            for (var index = 0; index < batch.Length; index++)
            {
                var metadata = hydrated[index];
                if (metadata.Failure?.Kind == GoogleApiFailureKind.NotFound) { missing.Add(batch[index].Id); }
                else if (metadata.Failure is { } error) { return (messages, missing, GmailFailureMapper.ProviderFailure(error)); }
                else { messages.Add(Summary(metadata.Value!)); }
            }
        }
        return (messages, missing, null);
    }

    public async Task<GmailMessageResult> ReadMessageAsync(GmailMessageRequest request, CancellationToken ct)
    {
        _ = context.RequireCaller();
        ct.ThrowIfCancellationRequested();
        if (GmailValidation.Validate(request) is { } invalid) { return GmailMessageResult.FromFailure(invalid); }
        await context.EnsureGrantBindingAsync().ConfigureAwait(true);
        if (context.GrantFailure(false) is { } unavailable) { return GmailMessageResult.FromFailure(unavailable); }

        using var trace = context.EnterGoogleTrace(await context.PayerAccountAsync().ConfigureAwait(true));
        var call = context.NewCallContext();
        try
        {
            var result = await context.UseCredentialAsync((credential, cancellation) => context.Api.ReadMessageAsync(credential.Value, call, request.MessageId, cancellation), ct).ConfigureAwait(true);
            if (result.Failure is { } fail) { return GmailMessageResult.FromFailure(GmailFailureMapper.ProviderFailure(fail)); }
            var message = result.Value!;
            return GmailMessageResult.FromValue(new(Summary(message.Metadata), Addresses(message.Metadata.To), Addresses(message.Metadata.Cc),
                JoinBody(message, "text/plain"), JoinBody(message, "text/html"), message.Truncated,
                [.. message.Omissions.Select(static omission => new GmailBodyOmission(omission.PartId, omission.MediaType, omission.Reason))], message.HasAttachments));
        }
        catch (BudgetExhaustedException) { return GmailMessageResult.FromFailure(GmailFailureMapper.Failure("budget_exhausted")); }
        catch (GmailCredentialException error) { return GmailMessageResult.FromFailure(GmailFailureMapper.Failure(error.Code)); }
    }

    private static string? JoinBody(GoogleMessageContent message, string mediaType)
    {
        var parts = message.BodyParts.Where(part => part.MimeType == mediaType).Select(static part => part.Content).ToArray();
        return parts.Length == 0 ? null : string.Concat(parts);
    }

    private static GmailMessageSummary Summary(GoogleMessageMetadata metadata)
        => new(metadata.Id, metadata.ThreadId, metadata.From, metadata.Subject, metadata.ReceivedAt,
            metadata.Snippet ?? "", metadata.LabelIds.Contains("UNREAD", StringComparer.Ordinal));

    private static string[] Addresses(string? header)
        => header is not null && InternetAddressList.TryParse(header, out var addresses)
            ? [.. addresses.Mailboxes.Select(static mailbox => mailbox.ToString())] : [];
}
