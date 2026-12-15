using DigitalBrain.Capabilities.Compute;
using DigitalBrain.Capabilities.Connections;
using MimeKit;

namespace IntoChat.OS.Modules.Google.Gmail;

internal sealed class GmailInboxReader(
    Func<IGmailApi> api,
    Func<GmailState> snapshot,
    Func<string> fullKey,
    Func<TimeProvider> clock,
    Action requireCaller,
    Func<Task> ensureGrantBinding,
    Func<bool, GmailFailure?> grantFailure,
    Func<Task<string>> payerAccount,
    Func<string, IDisposable> enterGoogleTrace,
    Func<string?, GoogleCallContext> newCallContext,
    Func<Func<Credential, CancellationToken, Task<GmailInboxResult>>, CancellationToken, Task<GmailInboxResult>> useCredentialInbox,
    Func<Func<Credential, CancellationToken, Task<GoogleApiResult<GoogleMessageContent>>>, CancellationToken, Task<GoogleApiResult<GoogleMessageContent>>> useCredentialMessage,
    Func<GoogleApiFailure, GmailFailure> providerFailure,
    Func<string, DateTimeOffset?, GmailFailure> failure)
{
    public async Task<GmailInboxResult> ReadInboxAsync(GmailInboxRequest request, CancellationToken ct)
    {
        requireCaller();
        ct.ThrowIfCancellationRequested();
        if (GmailValidation.Validate(request) is { } invalid) { return GmailInboxResult.FromFailure(invalid); }
        await ensureGrantBinding().ConfigureAwait(true);
        if (grantFailure(false) is { } unavailable) { return GmailInboxResult.FromFailure(unavailable); }
        var state = snapshot();
        string? pageToken = null;
        if (request.PageToken is not null && !GmailPageTokens.TryRead(request.PageToken, fullKey(),
            state.BoundMailbox!, state.GrantGeneration, state.PageTokenKey, out pageToken))
        { return GmailInboxResult.FromFailure(new("invalid_input", "The continuation does not belong to this mailbox grant.", [new("pageToken", "invalid", "Read a fresh inbox page.")])); }

        using var trace = enterGoogleTrace(await payerAccount().ConfigureAwait(true));
        var context = newCallContext(null);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30), clock());
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, deadline.Token);
        try
        {
            return await useCredentialInbox(async (credential, cancellation) =>
            {
                var gmailApi = api();
                var listed = await gmailApi.ListMessagesAsync(credential.Value, context, request.PageSize, pageToken, cancellation).ConfigureAwait(true);
                if (listed.Failure is { } fail) { return GmailInboxResult.FromFailure(providerFailure(fail)); }
                var page = listed.Value!;
                var messages = new List<GmailMessageSummary>();
                var missing = new List<string>();
                // Four metadata requests at a time; list order is retained despite concurrent transport.
                foreach (var batch in page.Messages.Chunk(4))
                {
                    var hydrated = await Task.WhenAll(batch.Select(message => gmailApi.ReadMetadataAsync(credential.Value, context, message.Id, cancellation))).ConfigureAwait(true);
                    for (var index = 0; index < batch.Length; index++)
                    {
                        var metadata = hydrated[index];
                        if (metadata.Failure?.Kind == GoogleApiFailureKind.NotFound) { missing.Add(batch[index].Id); }
                        else if (metadata.Failure is { } error) { return GmailInboxResult.FromFailure(providerFailure(error)); }
                        else { messages.Add(Summary(metadata.Value!)); }
                    }
                }
                var current = snapshot();
                var next = page.NextPageToken is null ? null : GmailPageTokens.Write(page.NextPageToken, fullKey(),
                    current.BoundMailbox!, current.GrantGeneration, current.PageTokenKey);
                return GmailInboxResult.FromValue(new([.. messages], next, [.. missing]));
            }, linked.Token).ConfigureAwait(true);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested && deadline.IsCancellationRequested)
        { return GmailInboxResult.FromFailure(failure("provider_unavailable", null)); }
        catch (BudgetExhaustedException) { return GmailInboxResult.FromFailure(failure("budget_exhausted", null)); }
        catch (InvalidDataException) { return GmailInboxResult.FromFailure(failure("provider_unavailable", null)); }
        catch (GmailCredentialException error) { return GmailInboxResult.FromFailure(failure(error.Code, null)); }
    }

    public async Task<GmailMessageResult> ReadMessageAsync(GmailMessageRequest request, CancellationToken ct)
    {
        requireCaller();
        ct.ThrowIfCancellationRequested();
        if (GmailValidation.Validate(request) is { } invalid) { return GmailMessageResult.FromFailure(invalid); }
        await ensureGrantBinding().ConfigureAwait(true);
        if (grantFailure(false) is { } unavailable) { return GmailMessageResult.FromFailure(unavailable); }
        using var trace = enterGoogleTrace(await payerAccount().ConfigureAwait(true));
        var context = newCallContext(null);
        try
        {
            var result = await useCredentialMessage((credential, cancellation) => api().ReadMessageAsync(credential.Value, context, request.MessageId, cancellation), ct).ConfigureAwait(true);
            if (result.Failure is { } fail) { return GmailMessageResult.FromFailure(providerFailure(fail)); }
            var message = result.Value!;
            string? Body(string mediaType)
            {
                var parts = message.BodyParts.Where(part => part.MimeType == mediaType).Select(part => part.Content).ToArray();
                return parts.Length == 0 ? null : string.Concat(parts);
            }
            return GmailMessageResult.FromValue(new(Summary(message.Metadata), Addresses(message.Metadata.To), Addresses(message.Metadata.Cc),
                Body("text/plain"), Body("text/html"), message.Truncated,
                [.. message.Omissions.Select(omission => new GmailBodyOmission(omission.PartId, omission.MediaType, omission.Reason))], message.HasAttachments));
        }
        catch (BudgetExhaustedException) { return GmailMessageResult.FromFailure(failure("budget_exhausted", null)); }
        catch (GmailCredentialException error) { return GmailMessageResult.FromFailure(failure(error.Code, null)); }
    }

    private static GmailMessageSummary Summary(GoogleMessageMetadata metadata)
        => new(metadata.Id, metadata.ThreadId, metadata.From, metadata.Subject, metadata.ReceivedAt,
            metadata.Snippet ?? "", metadata.LabelIds.Contains("UNREAD", StringComparer.Ordinal));

    private static string[] Addresses(string? header)
        => header is not null && InternetAddressList.TryParse(header, out var addresses)
            ? [.. addresses.Mailboxes.Select(mailbox => mailbox.ToString())] : [];
}
