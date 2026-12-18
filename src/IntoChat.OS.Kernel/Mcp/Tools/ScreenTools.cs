using System.ComponentModel;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.Flutter.Screens;
using IntoChat.OS.Runtime;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

using IntoChat.OS.Kernel.Mcp;
using IntoChat.OS.Modules.AI.Agents.Tools;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;

namespace IntoChat.OS.Kernel.Mcp.Tools;

/// <summary>
/// First-class MCP screen tools backed by <see cref="IScreenDirectory"/> so any MCP client
/// can discover open/available screens, inspect UI trees and controls, and click/submit controls without manual grain-key
/// choreography. No tool answers a confirmation: MCP is stamped as the agent, and a person answers on /confirmations/{planId}.
/// </summary>
[McpServerToolType]
internal sealed class ScreenTools(
    INeuronProxies brain,
    McpCaller caller,
    ILogger<ScreenTools> logger,
    DigitalBrain.Brains.IBrainCapabilityPolicy? capabilityPolicy = null)
{
    private readonly ILogger _logger = logger;

    private const string ListName = CanonicalScreenTools.ListName;
    private const string ReadName = CanonicalScreenTools.ReadName;
    private const string ActName = CanonicalScreenTools.ActName;
    private const string ComposeName = CanonicalScreenTools.ComposeName;

    private IScreenDirectory Directory(string tool) => brain.Get<IScreenDirectory>(IScreenDirectory.Key(caller.Stamp(tool).Brain.Value));
    private IDynamicScreen DynamicScreen(string tool, string screenId) => brain.Get<IDynamicScreen>(IDynamicScreen.Key(caller.Stamp(tool).Brain.Value, screenId));

    private async Task AdmitAsync(string tool, string appId, CancellationToken ct)
    {
        var stamp = caller.Stamp(tool);
        if (GuestSurface.Is(stamp) && !GuestSurface.MayOpen(appId))
        {
            throw new UnauthorizedAccessException($"A guest session cannot open screen '{appId}'.");
        }

        if (capabilityPolicy is not null)
        {
            var decision = await capabilityPolicy.EvaluateAsync(stamp.Brain.Value, DigitalBrain.Brains.BrainCapability.BuiltInApp, appId, ct).ConfigureAwait(false);
            if (!decision.Allowed)
            {
                throw new DigitalBrain.Brains.ClaimRequiredException(decision);
            }
        }
    }

    [McpServerTool(Name = ListName), Description(CanonicalScreenTools.ListDescription)]
    public Task<CallToolResult> List(CancellationToken cancellationToken = default)
        => McpToolResults.ExecuteAsync<ScreenTools>(async () =>
        {
            var stamp = caller.Stamp(ListName);
            var guest = GuestSurface.Is(stamp);
            var screens = await Directory(ListName).List().WaitAsync(cancellationToken).ConfigureAwait(false);
            if (guest)
            {
                screens = [.. screens.Where(screen => GuestSurface.MayOpen(screen.AppId))];
            }

            if (capabilityPolicy is { } policy && screens.Length > 0)
            {
                var allowed = new List<ScreenSummary>(screens.Length);
                foreach (var screen in screens)
                {
                    var decision = await policy.EvaluateAsync(
                        stamp.Brain.Value,
                        DigitalBrain.Brains.BrainCapability.BuiltInApp,
                        screen.AppId,
                        cancellationToken).ConfigureAwait(false);
                    if (decision.Allowed)
                    {
                        allowed.Add(screen);
                    }
                }

                screens = [.. allowed];
            }

            return McpToolResults.Json(screens, KernelMcpJsonContext.Default.IReadOnlyListScreenSummary);
        }, _logger);

    [McpServerTool(Name = ReadName), Description(CanonicalScreenTools.ReadDescription)]
    public Task<CallToolResult> Read(
        [Description("App id or runtime unit alias (for example 'creator', 'settings', 'datastudio', 'tasks', 'ino', 'confirmations', or a deployed unit alias).")] string appId,
        [Description("Optional workspace instance id (defaults to 'main').")] string instanceId = "main",
        CancellationToken cancellationToken = default)
        => McpToolResults.ExecuteAsync<ScreenTools>(async () =>
        {
            await AdmitAsync(ReadName, appId, cancellationToken).ConfigureAwait(false);
            var snapshot = await Directory(ReadName).Read(appId, instanceId).WaitAsync(cancellationToken).ConfigureAwait(false)
                ?? throw new KeyNotFoundException($"Screen '{appId}' was not found.");

            return McpToolResults.Json(snapshot, KernelMcpJsonContext.Default.ScreenSnapshot);
        }, _logger);

    [McpServerTool(Name = ActName), Description(CanonicalScreenTools.ActDescription)]
    public Task<CallToolResult> Act(
        [Description("App id or runtime unit alias.")] string appId,
        [Description("Control key from screen_read's controls array.")] string key,
        [Description("Optional field input value or action argument.")] string? value = null,
        [Description("Optional view generation from screen_read; the action is refused as stale when the screen has moved on. Omitted acts on the current view.")] long? generation = null,
        [Description("Optional workspace instance id (defaults to 'main').")] string instanceId = "main",
        CancellationToken cancellationToken = default)
        => McpToolResults.ExecuteAsync<ScreenTools>(async () =>
        {
            await AdmitAsync(ActName, appId, cancellationToken).ConfigureAwait(false);
            var result = await Directory(ActName).Act(appId, key, value, generation, instanceId).WaitAsync(cancellationToken).ConfigureAwait(false);
            return McpToolResults.Json(result, KernelMcpJsonContext.Default.ScreenActionResult);
        }, _logger);

    [McpServerTool(Name = ComposeName), Description(CanonicalScreenTools.ComposeDescription)]
    public Task<CallToolResult> Compose(
        [Description("Unique dynamic screen id (for example 'daily-brief' or 'jeffs-notes').")] string screenId,
        [Description("JSON-encoded ComposedViewSpec or compact <a2ui>...</a2ui> Express DSL (optional when forkFromScreenId is set).")] string? specJson = null,
        [Description("Optional existing dynamic screen id to fork from while preserving consented EntityContract bindings.")] string? forkFromScreenId = null,
        [Description("Optional override title when forking an existing screen.")] string? title = null,
        CancellationToken cancellationToken = default)
        => McpToolResults.ExecuteAsync<ScreenTools>(async () =>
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

            ComposedViewSpec? spec = null;
            if (!string.IsNullOrWhiteSpace(specJson))
            {
                if (A2uiExpressCompiler.IsExpressDsl(specJson))
                {
                    if (!A2uiExpressCompiler.TryCompile(specJson, screenId, out spec, out var compileError))
                    {
                        throw new ArgumentException($"Invalid A2UI Express DSL: {compileError}", nameof(specJson));
                    }
                }
                else
                {
                    spec = JsonSerializer.Deserialize(specJson, KernelMcpJsonContext.Default.ComposedViewSpec)
                        ?? throw new ArgumentException("specJson could not be deserialized into a ComposedViewSpec.", nameof(specJson));
                }

                if (!string.Equals(spec!.ScreenId, screenId, StringComparison.Ordinal))
                {
                    spec = spec with { ScreenId = screenId };
                }
            }

            var result = !string.IsNullOrWhiteSpace(forkFromScreenId)
                ? await DynamicScreen(ComposeName, screenId).Fork(forkFromScreenId, title, spec).WaitAsync(cancellationToken).ConfigureAwait(false)
                : await DynamicScreen(ComposeName, screenId).Compose(spec!).WaitAsync(cancellationToken).ConfigureAwait(false);
            return McpToolResults.Json(result, KernelMcpJsonContext.Default.DynamicScreenComposeResult);
        }, _logger);
}
