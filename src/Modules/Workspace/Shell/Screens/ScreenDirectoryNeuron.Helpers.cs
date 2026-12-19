using System.Text.Json;
using DigitalBrain.Confirmation;
using DigitalBrain.Operations;
using DigitalBrain.UI;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Approvals;
using IntoChat.OS.Modules.Flutter.Views;
using IntoChat.OS.Modules.Flutter.Workspace;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Flutter.Screens;

internal sealed partial class ScreenDirectoryNeuron
{
    private async Task<WorkspaceState?> TryReadWorkspaceAsync(string brainId)
    {
        try { return await ResolveNeuron<IWorkspace>(IWorkspace.Key(brainId)).Read(); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (logger is not null) { WarnWorkspaceReadFailed(logger, ex); }
            await Faulted("screen.directory.workspace", ex).ConfigureAwait(true);
            return null;
        }
    }

    private async Task<Dictionary<string, int>> ReadPendingApprovalsAsync(string brainId)
    {
        var pendingByApp = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var app in await ResolveNeuron<IApprovals>(IApprovals.Key(brainId)).Pending())
            {
                var target = string.IsNullOrEmpty(app.Subject) ? "confirmations" : app.Subject;
                pendingByApp[target] = pendingByApp.GetValueOrDefault(target) + 1;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (logger is not null) { WarnApprovalsReadFailed(logger, ex); }
            await Faulted("screen.directory.approvals", ex).ConfigureAwait(true);
            await TryReadInboxApprovalsAsync(brainId, pendingByApp);
        }
        return pendingByApp;
    }

    private async Task TryReadInboxApprovalsAsync(string brainId, Dictionary<string, int> pendingByApp)
    {
        try
        {
            var inbox = await ResolveNeuron<IConfirmationInbox>(IConfirmationInbox.Key(brainId)).Read();
            if (inbox.Pending.Length > 0) { pendingByApp["confirmations"] = inbox.Pending.Length; }
        }
        catch (Exception inboxEx) when (inboxEx is not OperationCanceledException)
        {
            if (logger is not null) { WarnInboxReadFailed(logger, inboxEx); }
            await Faulted("screen.directory.confirmation-inbox", inboxEx).ConfigureAwait(true);
        }
    }

    private async Task<IReadOnlyList<GalleryEntry>?> TryListAppStoreAsync(string brainId)
    {
        try { return await ResolveNeuron<IAppStore>(IAppStore.Key(brainId)).List(); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (logger is not null) { WarnAppStoreReadFailed(logger, ex); }
            await Faulted("screen.directory.app-store", ex).ConfigureAwait(true);
            return null;
        }
    }

    private async Task<JsonElement?> TrySerializeViewAsync(View viewObject)
    {
        try { return ViewValidation.Parse(ViewValidation.Serialize(viewObject)); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (logger is not null) { WarnSerializeFailed(logger, ex); }
            await Faulted("screen.directory.view-serialize", ex).ConfigureAwait(true);
            return null;
        }
    }

    private async Task<View?> TryDeserializeViewAsync(JsonElement rawView)
    {
        try { return rawView.Deserialize(WorkspaceJsonContext.Default.View); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (logger is not null) { WarnDeserializeFailed(logger, ex); }
            await Faulted("screen.directory.view-deserialize", ex).ConfigureAwait(true);
            return null;
        }
    }

    private async Task Faulted(string operation, Exception error)
    {
        var detail = error.Message.Length > 500 ? error.Message[..500] : error.Message;
        try { await Publish(new OperationFaulted(operation, "screen.directory.read", Retryable: true, detail)).ConfigureAwait(true); }
        catch (Exception publishError) when (publishError is not OperationCanceledException and not OutOfMemoryException)
        {
            if (logger is not null) { WarnPublishingFault(logger, publishError, operation); }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "publishing {Operation} fault")]
    private static partial void WarnPublishingFault(ILogger logger, Exception exception, string operation);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Workspace could not be read for screen directory.")]
    private static partial void WarnWorkspaceReadFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "IApprovals could not be read for screen directory.")]
    private static partial void WarnApprovalsReadFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "IConfirmationInbox could not be read for screen directory.")]
    private static partial void WarnInboxReadFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "IAppStore could not be read for screen directory.")]
    private static partial void WarnAppStoreReadFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "View serialization failed.")]
    private static partial void WarnSerializeFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "View deserialization failed.")]
    private static partial void WarnDeserializeFailed(ILogger logger, Exception exception);
}
