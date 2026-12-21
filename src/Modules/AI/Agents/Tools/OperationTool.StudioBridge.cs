using DigitalBrain;
using IntoChat.OS.Modules.ArtCraft;
using IntoChat.OS.Modules.Flutter.Workspace;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Agents.Tools;

internal sealed partial class OperationTool
{
    private static readonly TimeSpan StudioMountWaitBudget = TimeSpan.FromMilliseconds(150);
    private static Func<string, string, TimeSpan, TimeProvider?, CancellationToken, Task<bool>>? _studioMountWaiter;

    internal static void RegisterStudioMountWaiter(Func<string, string, TimeSpan, TimeProvider?, CancellationToken, Task<bool>> waiter)
        => _studioMountWaiter = waiter;

    internal static string BuildWindowOpenUri(string appId, string? doc = null)
    {
        var norm = appId.Trim();
        if (norm.StartsWith("app.", StringComparison.OrdinalIgnoreCase)) { norm = norm[4..]; }
        var baseUri = $"os://window/open?app={Uri.EscapeDataString(norm.ToLowerInvariant())}";
        return string.IsNullOrWhiteSpace(doc) ? baseUri : $"{baseUri}&doc={Uri.EscapeDataString(doc.Trim())}";
    }

    private async Task<string?> TryPrepareStudioWindowAsync(BrainId brain, Dictionary<string, object?> payload, CancellationToken ct)
    {
        var shortApp = _componentId.Value.StartsWith("app.", StringComparison.OrdinalIgnoreCase) ? _componentId.Value[4..] : _componentId.Value;
        if (!ArtCraftCatalog.IsArtCraftApp(shortApp)) { return null; }
        var doc = payload.TryGetValue("doc", out var d) ? d?.ToString()
            : payload.TryGetValue("document", out d) ? d?.ToString()
            : payload.TryGetValue("path", out d) ? d?.ToString()
            : payload.TryGetValue("input", out d) ? d?.ToString() : null;
        try { _ = await _proxies.Get<IWorkspace>(new NeuronId(brain, IWorkspace.Type, IWorkspace.DefaultKey)).OpenWindow(shortApp).ConfigureAwait(false); }
        catch (Exception ex) when (ex is not OperationCanceledException) { LogOptionalStudioPrepSkipped(_logger, ex, shortApp); }
        if (_studioMountWaiter is { } waiter)
        {
            try { _ = await waiter(brain.Value, shortApp, StudioMountWaitBudget, null, ct).ConfigureAwait(false); }
            catch (Exception ex) when (ex is not OperationCanceledException) { LogOptionalStudioPrepSkipped(_logger, ex, shortApp); }
        }
        return BuildWindowOpenUri(shortApp, doc);
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Optional studio mount handshake skipped for '{AppId}'.")]
    private static partial void LogOptionalStudioPrepSkipped(ILogger logger, Exception exception, string appId);
}
