using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using IntoChat.OS.Modules.Plugins;
using IntoChat.OS.Modules.Tools;

namespace IntoChat.OS.Modules.Google.Gmail;

internal static class GmailToolDispatcher
{
    private static readonly GmailStrictToolJsonContext ToolJsonContext = new(new JsonSerializerOptions(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        PropertyNameCaseInsensitive = false,
        MaxDepth = 16,
    });

    private static readonly ToolDescriptor InboxTool = new("gmail_read_inbox", "Read inbox",
        "Read one bounded inbox page. Continuations follow provider ordering and are not snapshots; missing messages are explicit.",
        """{"type":"object","properties":{"pageSize":{"type":"integer","minimum":1,"maximum":100,"default":25},"pageToken":{"type":["string","null"],"maxLength":8192}},"additionalProperties":false}""", true);
    private static readonly ToolDescriptor PreviewTool = new("gmail_preview_draft", "Preview draft",
        "Validate and retain a local draft preview for ten minutes. Creates no Google draft. Supply one to 100 recipients total; headers cannot contain CR or LF. Subject limit is 998 UTF-8 bytes; body limit is 256 KiB.",
        """{"type":"object","properties":{"to":{"type":"array","items":{"type":"string"},"maxItems":100},"cc":{"type":"array","items":{"type":"string"},"maxItems":100},"bcc":{"type":"array","items":{"type":"string"},"maxItems":100},"subject":{"type":"string","description":"May be empty; at most 998 UTF-8 bytes, without CR, LF or null characters."},"body":{"type":"string","description":"May be empty; at most 262144 UTF-8 bytes."}},"required":["to","cc","bcc","subject","body"],"additionalProperties":false}""", false);
    private static readonly ToolDescriptor CreateTool = new("gmail_create_draft", "Create draft",
        "Create a Google draft from a reviewed preview; never sends mail. Retain one request ID before calling and reuse it for recovery. Pending or Unknown does not authorize a new request. No automatic mutation retries.",
        """{"type":"object","properties":{"previewId":{"type":"string","minLength":1,"maxLength":128},"requestId":{"type":"string","minLength":1,"maxLength":128}},"required":["previewId","requestId"],"additionalProperties":false}""", false);
    private static readonly ToolDescriptor OperationTool = new("gmail_get_draft_operation", "Read draft operation",
        "Read the caller's retained local draft receipt, including after disconnect. Missing or expired receipts do not prove that no draft was created. Unknown requires review, not an automatic retry.",
        """{"type":"object","properties":{"requestId":{"type":"string","minLength":1,"maxLength":128}},"required":["requestId"],"additionalProperties":false}""", true);

    public static ToolSet Describe(bool hasAcceptedMailbox, bool hasDraftReceipts)
        => new("Gmail", hasAcceptedMailbox
            ? [InboxTool, PreviewTool, CreateTool, OperationTool]
            : hasDraftReceipts ? [OperationTool] : []);

    public static Task<ToolResult> RunAsync(
        string tool, string arguments,
        Func<GmailInboxRequest, CancellationToken, Task<GmailInboxResult>> readInbox,
        Func<GmailDraftRequest, CancellationToken, Task<GmailDraftPreviewResult>> previewDraft,
        Func<GmailCreateDraftRequest, CancellationToken, Task<GmailDraftCreationResult>> createDraft,
        Func<GmailDraftOperationRequest, CancellationToken, Task<GmailDraftOperationResult>> getDraftOperation,
        CancellationToken ct) => tool switch
        {
            "gmail_read_inbox" => DispatchInboxAsync(arguments, readInbox, ct),
            "gmail_preview_draft" => DispatchPreviewAsync(arguments, previewDraft, ct),
            "gmail_create_draft" => DispatchCreateAsync(arguments, createDraft, ct),
            "gmail_get_draft_operation" => DispatchOperationAsync(arguments, getDraftOperation, ct),
            _ => Task.FromResult(ToolResponse(new GmailFailure("invalid_input", "Choose an advertised Gmail tool.", [new("tool", "unknown", "The tool is not available.")]), true, ToolJsonContext.GmailFailure)),
        };

    private static async Task<ToolResult> DispatchInboxAsync(string arguments, Func<GmailInboxRequest, CancellationToken, Task<GmailInboxResult>> readInbox, CancellationToken ct)
    {
        var inbox = ParseToolRequest(arguments, ToolJsonContext.GmailInboxRequest) is { } req ? await readInbox(req, ct).ConfigureAwait(true) : GmailInboxResult.FromFailure(InvalidToolArguments());
        return ToolResponse(inbox, inbox.Failure is not null, ToolJsonContext.GmailInboxResult);
    }

    private static async Task<ToolResult> DispatchPreviewAsync(string arguments, Func<GmailDraftRequest, CancellationToken, Task<GmailDraftPreviewResult>> previewDraft, CancellationToken ct)
    {
        var preview = ParseToolRequest(arguments, ToolJsonContext.GmailDraftRequest) is { } req ? await previewDraft(req, ct).ConfigureAwait(true) : GmailDraftPreviewResult.FromFailure(InvalidToolArguments());
        return ToolResponse(preview, preview.Failure is not null, ToolJsonContext.GmailDraftPreviewResult);
    }

    private static async Task<ToolResult> DispatchCreateAsync(string arguments, Func<GmailCreateDraftRequest, CancellationToken, Task<GmailDraftCreationResult>> createDraft, CancellationToken ct)
    {
        var created = ParseToolRequest(arguments, ToolJsonContext.GmailCreateDraftRequest) is { } req ? await createDraft(req, ct).ConfigureAwait(true) : GmailDraftCreationResult.FromFailure(InvalidToolArguments());
        return ToolResponse(created, created.Failure is not null || FailedOperation(created.Value), ToolJsonContext.GmailDraftCreationResult);
    }

    private static async Task<ToolResult> DispatchOperationAsync(string arguments, Func<GmailDraftOperationRequest, CancellationToken, Task<GmailDraftOperationResult>> getDraftOperation, CancellationToken ct)
    {
        var op = ParseToolRequest(arguments, ToolJsonContext.GmailDraftOperationRequest) is { } req ? await getDraftOperation(req, ct).ConfigureAwait(true) : GmailDraftOperationResult.FromFailure(InvalidToolArguments());
        return ToolResponse(op, op.Failure is not null || FailedOperation(op.Value), ToolJsonContext.GmailDraftOperationResult);
    }

    public static ToolResult FailureResponse(GmailFailure failure) => ToolResponse(failure, true, ToolJsonContext.GmailFailure);

    private static T? ParseToolRequest<T>(string? arguments, JsonTypeInfo<T> typeInfo) where T : class
    {
        if (arguments is null || arguments.Length > 2 * 1024 * 1024) { return null; }
        try { return JsonSerializer.Deserialize(arguments, typeInfo); }
        catch (JsonException) { return null; }
    }

    private static GmailFailure InvalidToolArguments() => new("invalid_input", "Supply a JSON object matching the complete tool schema.",
        [new("request", "json", "The request contains invalid or unknown fields.")]);

    private static bool FailedOperation(GmailDraftOperation? operation)
        => operation?.Status is GmailDraftOperationStatus.Failed or GmailDraftOperationStatus.Unknown;

    private static ToolResult ToolResponse<T>(T result, bool error, JsonTypeInfo<T> typeInfo)
        => new(error, JsonSerializer.Serialize(result, typeInfo), []);
}
