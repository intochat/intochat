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

    private const string ListName = "screen_list";
    private const string ReadName = "screen_read";
    private const string ActName = "screen_act";

    private IScreenDirectory Directory(string tool) => brain.Get<IScreenDirectory>(IScreenDirectory.Key(caller.Stamp(tool).Brain.Value));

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

    [McpServerTool(Name = ListName), Description("List all available screens (built-in apps, open workspace surfaces, confirmations, and deployed runtime units) with pending approval counts.")]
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

    [McpServerTool(Name = ReadName), Description("Read the current rendered UI view, flat interactive controls list, generation token, and pending approvals for an app or runtime unit screen. A pending approval is the person's to answer in the shell; no tool answers it.")]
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

    [McpServerTool(Name = ActName), Description("Send the command of an interactive control (button click, field submit, navigation item) named by its key in screen_read's controls, with an optional value, through the app's screen (a child's control through its parent), returning the updated screen snapshot.")]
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
}
