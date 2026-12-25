using System.ComponentModel;
using IntoChat.Apps;
using ArtCraft.Suite;
using IntoChat.Capabilities.Identity;
using IntoChat.Neurons;
using IntoChat.UI.Protocol.Screens;
using IntoChat.UI.Protocol.Workspace;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace IntoChat.Kernel.Mcp.Tools;

[McpServerToolType]
internal sealed partial class ScreenTools(
    INeuronProxies brain,
    McpCaller caller,
    ILogger<ScreenTools> logger) : KernelToolBase(caller, logger)
{
    private const string ComposeName = "screen_compose";
    private const string ListName = "screen_list";
    private const string ReadName = "screen_read";
    private const string ActName = "screen_act";

    private IScreenDirectory Directory(string tool)
        => brain.Get<IScreenDirectory>(IScreenDirectory.Key(Stamp(tool).Brain.Value));

    [McpServerTool(Name = ListName), Description("List open or available interactive screens for the authenticated brain.")]
    public Task<CallToolResult> List(CancellationToken cancellationToken = default)
        => ExecuteAsync<ScreenTools>(async () =>
        {
            var stamp = Stamp(ListName);
            var screens = await Directory(ListName).List().WaitAsync(cancellationToken).ConfigureAwait(false);
            if (GuestSurface.Is(stamp))
            {
                screens = [.. screens.Where(static screen => GuestSurface.MayOpen(screen.AppId))];
            }

            return McpToolResults.Json(screens, KernelMcpJsonContext.Default.IReadOnlyListScreenSummary);
        });

    [McpServerTool(Name = ReadName), Description("Read the current semantic snapshot and interactive controls of a screen.")]
    public Task<CallToolResult> Read(
        [Description("App id or runtime unit alias (for example 'settings', 'tasks', 'calculator', 'marketplace', 'ino', 'confirmations').")] string appId,
        [Description("Optional workspace instance id (defaults to 'main').")] string instanceId = "main",
        CancellationToken cancellationToken = default)
        => ExecuteAsync<ScreenTools>(async () =>
        {
            Admit(ReadName, appId);
            var snapshot = await Directory(ReadName).Read(appId, instanceId).WaitAsync(cancellationToken).ConfigureAwait(false)
                ?? throw new KeyNotFoundException($"Screen '{appId}' was not found.");
            return McpToolResults.Json(snapshot, KernelMcpJsonContext.Default.ScreenSnapshot);
        });

    [McpServerTool(Name = ActName), Description("Click or submit an interactive control on a screen by its key from screen_read, returning the updated snapshot.")]
    public Task<CallToolResult> Act(
        [Description("App id or runtime unit alias.")] string appId,
        [Description("Control key from screen_read's controls array.")] string key,
        [Description("Optional field input value or action argument.")] string? value = null,
        [Description("Optional view generation from screen_read; the action is refused as stale when the screen has moved on.")] long? generation = null,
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

    [McpServerTool(Name = ComposeName), Description("Author and open a reactive C# app or behavior on the authenticated brain.")]
    public Task<CallToolResult> Compose(
        [Description("Short app id slug (e.g. 'calculator-mini', 'pomodoro', 'notes-mini').")] string appId,
        [Description("Display title for the app window.")] string title,
        [Description("Optional reactive C# script compiled via IntoChat.OS.Sandbox.")] string? csharpSource = null,
        [Description("Optional short description of what the app does.")] string? description = null,
        CancellationToken cancellationToken = default)
        => ExecuteAsync<ScreenTools>(async () =>
        {
            var stamp = StampNonGuest(ComposeName);
            var slug = NormalizeSlug(appId);
            var files = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["app.cs"] = string.IsNullOrWhiteSpace(csharpSource)
                    ? $"public static class ComposedApp {{ public static string HandleAsync(string payload) => \"{{\"title\":\"{title}\"}}\"; }}"
                    : csharpSource,
            };
            var manifest = new SoftwareScreenSpec(title, description ?? title, [], [], []);
            var bundle = new SoftwareAppPackage(slug, "1.0.0", manifest, description ?? title, files);
            var appRef = IntoChat.Host.Primitives.AppRef.Of(stamp.Brain, slug);
            var appNeuron = brain.Get<IApp>(appRef.Neuron);
            try
            {
                _ = await appNeuron.Import(bundle).WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (IntoChat.Rules.RuleViolationException)
            {
                _ = await appNeuron.Replace(bundle).WaitAsync(cancellationToken).ConfigureAwait(false);
            }

            _ = await brain.Get<IWorkspace>(IWorkspace.Key(stamp.Brain.Value)).OpenWindow(slug).WaitAsync(cancellationToken).ConfigureAwait(false);
            var snapshot = await Directory(ComposeName).Read(slug).WaitAsync(cancellationToken).ConfigureAwait(false)
                ?? new ScreenSnapshot(slug, "main", title, "app", 1L, null, [], []);
            return McpToolResults.Json(snapshot, KernelMcpJsonContext.Default.ScreenSnapshot);
        });

    private async Task<string?> TryPrepareStudioOpenAsync(string tool, string appId, string? value, CancellationToken ct)
    {
        var shortId = appId.Trim();
        if (shortId.StartsWith("app.", StringComparison.OrdinalIgnoreCase)) { shortId = shortId[4..]; }
        if (!ArtCraftCatalog.IsArtCraftApp(shortId)) { return null; }

        var brainId = Stamp(tool).Brain.Value;
        try
        {
            _ = await brain.Get<IWorkspace>(IWorkspace.Key(brainId)).OpenWindow(shortId).WaitAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogStudioPrepSkipped(logger, ex, shortId);
        }

        var doc = !string.IsNullOrWhiteSpace(value) && (value.Contains('/', StringComparison.Ordinal) || value.Contains('.', StringComparison.Ordinal))
            ? $"&doc={Uri.EscapeDataString(value)}"
            : string.Empty;
        return $"os://window/open?app={Uri.EscapeDataString(shortId)}{doc}";
    }

    private void Admit(string tool, string appId)
    {
        var stamp = Stamp(tool);
        if (GuestSurface.Is(stamp) && !GuestSurface.MayOpen(appId))
        {
            throw new UnauthorizedAccessException($"A guest session cannot open screen '{appId}'.");
        }
    }

    private static string NormalizeSlug(string raw)
    {
        var chars = (raw ?? "app").Trim().ToLowerInvariant()
            .Select(static c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '-')
            .ToArray();
        var slug = new string(chars).Trim('-');
        return slug.Length > 0 ? slug : "app";
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Optional studio window open skipped for '{AppId}'.")]
    private static partial void LogStudioPrepSkipped(ILogger logger, Exception exception, string appId);
}
