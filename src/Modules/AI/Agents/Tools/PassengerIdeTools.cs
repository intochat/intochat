using System.ComponentModel;
using System.Text.Json;
using IntoChat.OS.Access;
using IntoChat.OS.Brains;
using IntoChat.OS.Host.Http.Surface;
using IntoChat.OS.Modules.Passenger;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Agents.Tools;

internal static class PassengerIdeTools
{
    private const int MaxActivatedIdeTools = 32;

    public static AIFunction CreateActivatePassengerIdeFunction(
        NeuronSurface restrictedSurface,
        EdgeAuthority? edge,
        string conversation,
        List<AIFunction> routableTools,
        List<AIFunction> allTools,
        List<AITool> activeTools,
        List<AITool> additionalTools,
        ChatOptions turnOptions,
        ILogger? logger = null)
        => AIFunctionFactory.Create(
            async (
                [Description("Optional local repository or solution folder path to open in Passenger IDE (defaults to the active codebase session or configured repository).")] string? workspacePath = null,
                [Description("Optional keyword filter to narrow activated Passenger IDE tools (e.g. 'symbol', 'diagnostics', 'refactor', 'debug', 'test'). Leave empty to load core semantic & build tools.")] string? filter = null,
                CancellationToken ct = default) =>
                await ActivateIdeAsync(restrictedSurface, edge, conversation, workspacePath, filter, routableTools, allTools, activeTools, additionalTools, turnOptions, logger, ct).ConfigureAwait(false),
            new AIFunctionFactoryOptions
            {
                Name = AgentToolSet.ActivatePassengerIdeName,
                Description = "Provision (if needed) and connect Passenger IDE over headless MCP for C#/MSBuild/XAML semantic codebase navigation, symbol lookup, usages, diagnostics, refactoring, builds, and test runs.",
                AdditionalProperties = AgentToolSet.CoreToolProperties,
                SerializerOptions = AgentToolSetJsonContext.Default.Options,
            });

    private static async Task<PassengerActivateIdeResult> ActivateIdeAsync(
        NeuronSurface restrictedSurface,
        EdgeAuthority? edge,
        string conversation,
        string? workspacePath,
        string? filter,
        List<AIFunction> routableTools,
        List<AIFunction> allTools,
        List<AITool> activeTools,
        List<AITool> additionalTools,
        ChatOptions turnOptions,
        ILogger? logger,
        CancellationToken ct)
    {
        var brainId = BrainKey.BrainOf(conversation);
        var ideKey = string.IsNullOrWhiteSpace(brainId) ? IPassengerIde.DefaultKey : $"{brainId}/{IPassengerIde.DefaultKey}";
        var openArgs = JsonSerializer.Serialize(new PassengerOpenIdeArgs(string.IsNullOrWhiteSpace(workspacePath) ? null : workspacePath.Trim()), AiModulePascalJsonContext.Default.PassengerOpenIdeArgs);

        JsonElement? sessionEl = null;
        await AgentTools.Marked(edge, conversation, async () =>
        {
            sessionEl = await restrictedSurface.Call(typeof(IPassengerIde).FullName!, ideKey, nameof(IPassengerIde.Open), openArgs, ct).ConfigureAwait(false);
            return sessionEl is { } el ? el : string.Empty;
        }).ConfigureAwait(false);

        var loaded = await ToolSourceTools.ForKeys(restrictedSurface, [$"{brainId}/connection/mcp/{IPassengerIde.McpConnectionName}"], edge, conversation, ct, logger).ConfigureAwait(false);
        var selected = SelectTools(loaded, filter);
        ToolSurfaceRouter.AddWidenedTools(selected, routableTools, allTools, activeTools, additionalTools, turnOptions, FunctionInvokingChatClient.CurrentContext?.Options);

        var resolvedWorkspace = sessionEl is { ValueKind: JsonValueKind.Object } obj
            ? ToolSourceSchemaHelper.GetString(obj, "workspacePath", "WorkspacePath") ?? workspacePath ?? string.Empty
            : workspacePath ?? string.Empty;
        var version = sessionEl is { ValueKind: JsonValueKind.Object } vObj
            ? ToolSourceSchemaHelper.GetString(vObj, "version", "Version") ?? IPassengerIde.PinnedVersion
            : IPassengerIde.PinnedVersion;

        return new PassengerActivateIdeResult(
            version,
            resolvedWorkspace,
            loaded.Count,
            selected.Count,
            selected.Select(static f => new ToolSearchMatchResult(f.Name, f.Description)).ToArray());
    }

    private static IReadOnlyList<AIFunction> SelectTools(IReadOnlyList<AIFunction> loaded, string? filter)
    {
        if (loaded.Count <= MaxActivatedIdeTools) { return loaded; }
        if (!string.IsNullOrWhiteSpace(filter)) { return ToolCatalogFilter.RankLexically(loaded, filter, MaxActivatedIdeTools); }

        string[] priority =
        [
            "passenger_workspace", "passenger_open", "passenger_find_symbol", "passenger_outline",
            "passenger_symbol_info", "passenger_definition", "passenger_usages", "passenger_hierarchy",
            "passenger_find_in_files", "passenger_editor_text", "passenger_edit", "passenger_diagnostics",
            "passenger_code_actions", "passenger_apply_code_action", "passenger_rename", "passenger_refactor",
            "passenger_format", "passenger_build", "passenger_tests_list", "passenger_tests_run",
            "passenger_vcs_status", "passenger_vcs_log", "passenger_dependencies", "passenger_nuget_search",
        ];
        var prioritized = new List<AIFunction>(MaxActivatedIdeTools);
        var byName = loaded.ToDictionary(static f => f.Name, StringComparer.Ordinal);
        foreach (var name in priority)
        {
            if (byName.TryGetValue(name, out var fn)) { prioritized.Add(fn); }
        }
        foreach (var fn in loaded)
        {
            if (prioritized.Count >= MaxActivatedIdeTools) { break; }
            if (!prioritized.Contains(fn)) { prioritized.Add(fn); }
        }
        return prioritized;
    }
}

internal sealed record PassengerActivateIdeResult(
    string Version,
    string WorkspacePath,
    int TotalIdeTools,
    int ActivatedCount,
    ToolSearchMatchResult[] ActivatedTools);
