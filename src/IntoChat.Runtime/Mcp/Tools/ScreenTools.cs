using System.ComponentModel;
using IntoChat.Neurons;
using IntoChat.Modules.AI.Agents.Tools;
using IntoChat.Modules.Apps;
using IntoChat.Modules.ArtCraft;
using IntoChat.Modules.Flutter.Screens;
using IntoChat.Modules.Flutter.Workspace;
using IntoChat.Capabilities.Identity;
using IntoChat.Runtime;
using IntoChat.Treg;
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
    private const string ComposeName = CanonicalScreenTools.ComposeName;
    private const string ListName = CanonicalScreenTools.ListName;
    private const string ReadName = CanonicalScreenTools.ReadName;
    private const string ActName = CanonicalScreenTools.ActName;
    private static readonly TimeSpan StudioMountWaitBudget = TimeSpan.FromMilliseconds(150);
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    private IScreenDirectory Directory(string tool) => brain.Get<IScreenDirectory>(IScreenDirectory.Key(Stamp(tool).Brain.Value));

    [McpServerTool(Name = ComposeName), Description(CanonicalScreenTools.ComposeDescription)]
    public Task<CallToolResult> Compose(
        [Description("Short app id slug (e.g. 'calculator', 'pomodoro', 'notes-mini').")] string appId,
        [Description("Display title for the app window.")] string title,
        [Description("Optional reactive C# script using DigitalBrain Signal/INeuron and IntoChat.UI View/Kit compiled via IntoChat.Worker.")] string? csharpSource = null,
        [Description("Optional short description of what the app does.")] string? description = null,
        [Description("Optional operation names supported by the app.")] string[]? operations = null,
        CancellationToken cancellationToken = default)
        => ExecuteAsync<ScreenTools>(async () =>
        {
            var stamp = Stamp(ComposeName);
            var authored = AppAuthoringService.AuthorApp(appId, title, csharpSource, description, operations);
            Admit(ComposeName, authored.AppId);
            var appRef = IntoChat.Host.Primitives.AppRef.Of(stamp.Brain, authored.AppId);
            var appNeuron = brain.Get<IApp>(appRef.Neuron);
            try
            {
                _ = await appNeuron.Import(authored.Bundle).WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (IntoChat.Rules.RuleViolationException)
            {
                _ = await appNeuron.Replace(authored.Bundle).WaitAsync(cancellationToken).ConfigureAwait(false);
            }

            _ = await brain.Get<IWorkspace>(IWorkspace.Key(stamp.Brain.Value)).OpenWindow(authored.AppId).WaitAsync(cancellationToken).ConfigureAwait(false);
            var snapshot = await Directory(ComposeName).Read(authored.AppId).WaitAsync(cancellationToken).ConfigureAwait(false)
                ?? new ScreenSnapshot(authored.AppId, "main", authored.Title, "app", 1L, null, [], []);
            return McpToolResults.Json(snapshot, KernelMcpJsonContext.Default.ScreenSnapshot);
        });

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
            Admit(ReadName, appId);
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
            Admit(ActName, appId);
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

    private void Admit(string tool, string appId)
    {
        var stamp = Stamp(tool);
        if (GuestSurface.Is(stamp) && !GuestSurface.MayOpen(appId))
        {
            throw new UnauthorizedAccessException($"A guest session cannot open screen '{appId}'.");
        }
    }
}
