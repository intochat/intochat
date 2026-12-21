using System.ComponentModel;
using System.Text.Json;
using DigitalBrain.Brains;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Agents.Tools;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.ArtCraft;
using IntoChat.OS.Modules.Flutter.Screens;
using IntoChat.OS.Modules.Flutter.Workspace;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Runtime;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace IntoChat.OS.Kernel.Mcp.Tools;

[McpServerToolType]
internal sealed partial class ScreenTools(
    INeuronProxies brain,
    McpCaller caller,
    ILogger<ScreenTools> logger,
    IBrainCapabilityPolicy? capabilityPolicy = null,
    TimeProvider? timeProvider = null) : KernelToolBase(caller, logger)
{
    private const string ListName = CanonicalScreenTools.ListName;
    private const string ReadName = CanonicalScreenTools.ReadName;
    private const string ActName = CanonicalScreenTools.ActName;
    private const string ComposeName = CanonicalScreenTools.ComposeName;
    private static readonly TimeSpan StudioMountWaitBudget = TimeSpan.FromMilliseconds(150);
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    private IScreenDirectory Directory(string tool) => brain.Get<IScreenDirectory>(IScreenDirectory.Key(Stamp(tool).Brain.Value));
    private IDynamicScreen DynamicScreen(string tool, string screenId) => brain.Get<IDynamicScreen>(IDynamicScreen.Key(Stamp(tool).Brain.Value, screenId));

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

    [McpServerTool(Name = ComposeName), Description(CanonicalScreenTools.ComposeDescription)]
    public Task<CallToolResult> Compose(
        [Description("Unique dynamic screen id (for example 'daily-brief' or 'jeffs-notes').")] string screenId,
        [Description("JSON-encoded ComposedViewSpec or compact <a2ui>...</a2ui> Express DSL (optional when forkFromScreenId is set).")] string? specJson = null,
        [Description("Optional existing dynamic screen id to fork from while preserving consented EntityContract bindings.")] string? forkFromScreenId = null,
        [Description("Optional override title when forking an existing screen.")] string? title = null,
        CancellationToken cancellationToken = default)
        => ExecuteAsync<ScreenTools>(() => ComposeCoreAsync(screenId, specJson, forkFromScreenId, title, cancellationToken));

    private async Task<CallToolResult> ListScreensCoreAsync(CancellationToken cancellationToken)
    {
        var stamp = Stamp(ListName);
        var screens = await Directory(ListName).List().WaitAsync(cancellationToken).ConfigureAwait(false);
        if (GuestSurface.Is(stamp))
        {
            screens = [.. screens.Where(screen => GuestSurface.MayOpen(screen.AppId))];
        }

        if (capabilityPolicy is { } policy && screens.Length > 0)
        {
            screens = await FilterAllowedScreensAsync(policy, stamp.Brain.Value, screens, cancellationToken).ConfigureAwait(false);
        }

        return McpToolResults.Json(screens, KernelMcpJsonContext.Default.IReadOnlyListScreenSummary);
    }

    private static async Task<ScreenSummary[]> FilterAllowedScreensAsync(
        IBrainCapabilityPolicy policy, string brainId, ScreenSummary[] screens, CancellationToken cancellationToken)
    {
        var allowed = new List<ScreenSummary>(screens.Length);
        foreach (var screen in screens)
        {
            var decision = await policy.EvaluateAsync(brainId, BrainCapability.BuiltInApp, screen.AppId, cancellationToken).ConfigureAwait(false);
            if (decision.Allowed)
            {
                allowed.Add(screen);
            }
        }

        return [.. allowed];
    }

    private async Task<CallToolResult> ComposeCoreAsync(
        string screenId, string? specJson, string? forkFromScreenId, string? title, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(screenId))
        {
            throw new ArgumentException("screenId must not be empty.", nameof(screenId));
        }

        if (string.IsNullOrWhiteSpace(specJson) && string.IsNullOrWhiteSpace(forkFromScreenId))
        {
            throw new ArgumentException("Provide either specJson (JSON or <a2ui> Express DSL) or forkFromScreenId.", nameof(specJson));
        }

        await AdmitAsync(ComposeName, IDynamicScreen.TypeName, cancellationToken).ConfigureAwait(false);
        var spec = ParseComposeSpec(screenId, specJson);
        var result = !string.IsNullOrWhiteSpace(forkFromScreenId)
            ? await DynamicScreen(ComposeName, screenId).Fork(forkFromScreenId, title, spec).WaitAsync(cancellationToken).ConfigureAwait(false)
            : await DynamicScreen(ComposeName, screenId).Compose(spec!).WaitAsync(cancellationToken).ConfigureAwait(false);
        return McpToolResults.Json(result, KernelMcpJsonContext.Default.DynamicScreenComposeResult);
    }

    private static ComposedViewSpec? ParseComposeSpec(string screenId, string? specJson)
    {
        if (string.IsNullOrWhiteSpace(specJson))
        {
            return null;
        }

        ComposedViewSpec spec;
        if (A2uiExpressCompiler.IsExpressDsl(specJson))
        {
            if (!A2uiExpressCompiler.TryCompile(specJson, screenId, out var compiled, out var compileError) || compiled is null)
            {
                throw new ArgumentException($"Invalid A2UI Express DSL: {compileError}", nameof(specJson));
            }

            spec = compiled;
        }
        else
        {
            spec = JsonSerializer.Deserialize(specJson, KernelMcpJsonContext.Default.ComposedViewSpec)
                ?? throw new ArgumentException("specJson could not be deserialized into a ComposedViewSpec.", nameof(specJson));
        }

        return string.Equals(spec.ScreenId, screenId, StringComparison.Ordinal) ? spec : spec with { ScreenId = screenId };
    }

    private async Task AdmitAsync(string tool, string appId, CancellationToken ct)
    {
        var stamp = Stamp(tool);
        if (GuestSurface.Is(stamp) && !GuestSurface.MayOpen(appId))
        {
            throw new UnauthorizedAccessException($"A guest session cannot open screen '{appId}'.");
        }

        if (capabilityPolicy is not null)
        {
            var decision = await capabilityPolicy.EvaluateAsync(stamp.Brain.Value, BrainCapability.BuiltInApp, appId, ct).ConfigureAwait(false);
            if (!decision.Allowed)
            {
                throw new ClaimRequiredException(decision);
            }
        }
    }
}
