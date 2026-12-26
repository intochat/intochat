using IntoChat.Sdk.UI.Host.Views;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.Tools.Confirmation;
using IntoChat.Sdk.Storage.Operations;
using IntoChat.Sdk.Tools.Approvals;
using IntoChat.Sdk.UI.Views;
using IntoChat.Sdk.UI.Host.Protocol.Workspace;
using Microsoft.Extensions.Logging;

namespace IntoChat.Software.UI.Internal.Shell.Screens;

internal sealed partial class ScreenDirectory
{
    private async Task<WorkspaceState?> TryReadWorkspaceAsync(string brainId)
    {
        try { return await ResolveNeuron<IWorkspace>(IWorkspace.Key(brainId)).Read(); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (logger is not null) { WarnWorkspaceReadFailed(logger, ex); }
            await Faulted("screen.directory.workspace", ex);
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
            await Faulted("screen.directory.approvals", ex);
            await TryReadInboxApprovalsAsync(brainId, pendingByApp);
        }
        return pendingByApp;
    }

    private async Task TryReadInboxApprovalsAsync(string brainId, Dictionary<string, int> pendingByApp)
    {
        try
        {
            var pending = await ResolveNeuron<IConfirmations>(IConfirmations.Key(brainId)).Pending();
            if (pending.Length > 0) { pendingByApp["confirmations"] = pending.Length; }
        }
        catch (Exception inboxEx) when (inboxEx is not OperationCanceledException)
        {
            if (logger is not null) { WarnInboxReadFailed(logger, inboxEx); }
            await Faulted("screen.directory.confirmation-inbox", inboxEx);
        }
    }

    private async Task<IReadOnlyList<GalleryEntry>?> TryListAppStoreAsync(string brainId)
    {
        try { return await ResolveNeuron<IAppStore>(IAppStore.Key(brainId)).List(); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (logger is not null) { WarnAppStoreReadFailed(logger, ex); }
            await Faulted("screen.directory.app-store", ex);
            return null;
        }
    }

    private async Task<JsonElement?> TrySerializeViewAsync(View viewObject)
    {
        try { return ViewValidation.Parse(ViewValidation.Serialize(viewObject)); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (logger is not null) { WarnSerializeFailed(logger, ex); }
            await Faulted("screen.directory.view-serialize", ex);
            return null;
        }
    }

    private async Task<View?> TryDeserializeViewAsync(JsonElement rawView)
    {
        try { return rawView.Deserialize(UiShellJsonContext.Default.View); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (logger is not null) { WarnDeserializeFailed(logger, ex); }
            await Faulted("screen.directory.view-deserialize", ex);
            return null;
        }
    }

    private Task Faulted(string operation, Exception error)
    {
        if (logger is not null) { WarnPublishingFault(logger, error, operation); }
        return Task.CompletedTask;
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
