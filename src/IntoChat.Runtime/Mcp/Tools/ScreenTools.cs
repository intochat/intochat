using System.ComponentModel;
using IntoChat.Neurons;
using IntoChat.Modules.AI.Agents.Tools;
using IntoChat.Modules.Apps;
using IntoChat.Modules.ArtCraft;
using IntoChat.Modules.Flutter.Screens;
using IntoChat.Modules.Flutter.Workspace;
using IntoChat.Capabilities.Identity;
using IntoChat.Runtime;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace IntoChat.Kernel.Mcp.Tools;

[McpServerToolType]
internal sealed partial class ScreenTools(
    INeuronProxies brain,
    McpCaller caller,
    ILogger<ScreenTools> logger,
    TimeProvider? timeProvider = null) : KernelToolBase(caller, logger)
{
    private const string ListName = CanonicalScreenTools.ListName;
    private const string ReadName = CanonicalScreenTools.ReadName;
    private const string ActName = CanonicalScreenTools.ActName;
    private static readonly TimeSpan StudioMountWaitBudget = TimeSpan.FromMilliseconds(150);
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    private IScreenDirectory Directory(string tool) => brain.Get<IScreenDirectory>(IScreenDirectory.Key(Stamp(tool).Brain.Value));

    [McpServerTool(Name = ListName), Description(CanonicalScreenTools.ListDescription)]
    public Task<CallToolResult> List(CancellationToken cancellationToken = default)
        => ExecuteAsync<ScreenTools>(() => ListScreensCoreAsync(cancellationToken));

    [McpServerTool(Name = ReadName), Description(CanonicalScreenTools.ReadDescription)]
    public Task<CallToolResult> Read(
        [Description("App id or runtime unit alias (for example 'creator', 'settings', 'datastudio', 'tasks', 'ino', 'confirmations', or a deployed unit alias).")] string appId,
        [Description("Optional workspace instance id (defaults to 'main').")] string instanceId = "main",
        CancellationToken cancellationToken = default)
        => ExecuteAsync<ScreenTools>(async () =>
        {
            await AdmitAsync(ReadName, appId, cancellationToken).ConfigureAwait(false);
            var snapshot = await Directory(ReadName).Read(appId, instanceId).WaitAsync(cancellationToken).ConfigureAwait(false)
                ?? throw new KeyNotFoundException($"Screen '{appId}' was not found.");
            return McpToolResults.Json(snapshot, KernelMcpJsonContext.Default.ScreenSnapshot);
        });

    [McpServerTool(Name = ActName), Description(CanonicalScreenTools.ActDescription)]
    public Task<CallToolResult> Act(
        [Description("App id or runtime unit alias.")] string appId,
        [Description("Control key from screen_read's controls array.")] string key,
        [Description("Optional field input value or action argument.")] string? value = null,
        [Description("Optional view generation from screen_read; the action is refused as stale when the screen has moved on. Omitted acts on the current view.")] long? generation = null,
        [Description("Optional workspace instance id (defaults to 'main').")] string instanceId = "main",
        CancellationToken cancellationToken = default)
        => ExecuteAsync<ScreenTools>(async () =>
        {
            await AdmitAsync(ActName, appId, cancellationToken).ConfigureAwait(false);
            var windowOpenUri = await TryPrepareStudioOpenAsync(ActName, appId, value, cancellationToken).ConfigureAwait(false);
            var result = await Directory(ActName).Act(appId, key, value, generation, instanceId).WaitAsync(cancellationToken).ConfigureAwait(false);
            if (windowOpenUri is not null && !result.Message.Contains("os://window/open", StringComparison.OrdinalIgnoreCase))
            {
                result = result with { Message = $"{result.Message} ({windowOpenUri})" };
            }
            return McpToolResults.Json(result, KernelMcpJsonContext.Default.ScreenActionResult);
        });

    internal static string BuildWindowOpenUri(string appId, string? doc = null)
        => OperationTool.BuildWindowOpenUri(appId, doc);

    private async Task<string?> TryPrepareStudioOpenAsync(string tool, string appId, string? value, CancellationToken ct)
    {
        var shortId = appId.Trim();
        if (shortId.StartsWith("app.", StringComparison.OrdinalIgnoreCase)) { shortId = shortId[4..]; }
        if (!ArtCraftCatalog.IsArtCraftApp(shortId)) { return null; }
        var brainId = Stamp(tool).Brain.Value;
        try { _ = await brain.Get<IWorkspace>(IWorkspace.Key(brainId)).OpenWindow(shortId).WaitAsync(ct).ConfigureAwait(false); }
        catch (Exception ex) when (ex is not OperationCanceledException) { LogStudioPrepSkipped(logger, ex, shortId); }
        try { _ = await ArtCraftWebEndpoints.WaitForStudioBridgeReadyAsync(brainId, shortId, StudioMountWaitBudget, _timeProvider, ct).ConfigureAwait(false); }
        catch (Exception ex) when (ex is not OperationCanceledException) { LogStudioPrepSkipped(logger, ex, shortId); }
        var doc = !string.IsNullOrWhiteSpace(value) && (value.Contains('/', StringComparison.Ordinal) || value.Contains('.', StringComparison.Ordinal)) ? value : null;
        return BuildWindowOpenUri(shortId, doc);
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Optional studio window open or bridge handshake skipped for '{AppId}'.")]
    private static partial void LogStudioPrepSkipped(ILogger logger, Exception exception, string appId);

    private async Task<CallToolResult> ListScreensCoreAsync(CancellationToken cancellationToken)
    {
        var stamp = Stamp(ListName);
        var screens = await Directory(ListName).List().WaitAsync(cancellationToken).ConfigureAwait(false);
        if (GuestSurface.Is(stamp))
        {
            screens = [.. screens.Where(screen => GuestSurface.MayOpen(screen.AppId))];
        }

        return McpToolResults.Json(screens, KernelMcpJsonContext.Default.IReadOnlyListScreenSummary);
    }

    private async Task AdmitAsync(string tool, string appId, CancellationToken ct)
    {
        var stamp = Stamp(tool);
        if (GuestSurface.Is(stamp) && !GuestSurface.MayOpen(appId))
        {
            throw new UnauthorizedAccessException($"A guest session cannot open screen '{appId}'.");
        }

    }
}
