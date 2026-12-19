using System.ComponentModel;
using System.Text.Json;
using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Runtime.Http.Surface;
using IntoChat.OS.Modules.Flutter.Screens;
using Microsoft.Extensions.AI;

namespace IntoChat.OS.Modules.AI.Agents.Tools;

internal static class CoreScreenToolFactory
{
    public static IReadOnlyList<AIFunction> CreateCoreScreenTools(NeuronSurface restrictedSurface, EdgeAuthority? edge, string conversation)
    {
        var brainId = BrainKey.BrainOf(conversation);
        var directoryKey = string.IsNullOrWhiteSpace(brainId) ? IScreenDirectory.DefaultKey : IScreenDirectory.Key(brainId);
        return
        [
            CreateComposeTool(restrictedSurface, edge, conversation, brainId),
            CreateListTool(restrictedSurface, edge, conversation, directoryKey),
            CreateReadTool(restrictedSurface, edge, conversation, directoryKey),
            CreateActTool(restrictedSurface, edge, conversation, directoryKey),
        ];
    }

    public static AIFunction CreateToolsSearchFunction(List<AIFunction> routableTools, List<AITool> activeTools, ChatOptions turnOptions)
        => AIFunctionFactory.Create(
            ([Description("English keywords matching tool names or descriptions (e.g. 'contact count crm', 'file write', 'linear issue'). Always translate non-English intents to English keywords.")] string query) =>
            {
                var matches = ToolCatalogFilter.RankLexically(routableTools, query, k: 12, requirePositiveScore: true);
                var activeNames = activeTools.OfType<AIFunction>().Select(static t => t.Name).ToHashSet(StringComparer.Ordinal);
                var widened = false;
                foreach (var match in matches)
                {
                    if (activeNames.Add(match.Name))
                    {
                        activeTools.Add(match);
                        widened = true;
                    }
                }

                if (widened)
                {
                    ToolSurfaceRouter.SyncTools(activeTools, turnOptions, FunctionInvokingChatClient.CurrentContext?.Options);
                }

                return matches.Select(static m => new ToolSearchMatchResult(m.Name, m.Description)).ToArray();
            },
            new AIFunctionFactoryOptions
            {
                Name = AgentToolSet.ToolsSearchName,
                Description = "Search all available MCP and OS tools by English keywords and enable matching tools immediately for this turn.",
                AdditionalProperties = AgentToolSet.CoreToolProperties,
                SerializerOptions = AgentToolSetJsonContext.Default.Options,
            });

    private static AIFunction CreateComposeTool(NeuronSurface restrictedSurface, EdgeAuthority? edge, string conversation, string brainId)
        => AIFunctionFactory.Create(
            async (
                [Description("ComposedViewSpec JSON: {\"screenId\":\"calc\",\"title\":\"Calculator\",\"nodes\":[{\"key\":\"d\",\"component\":\"Display/Text\",\"label\":\"0\"},{\"key\":\"b1\",\"component\":\"Control/Button\",\"label\":\"1\",\"value\":\"1\",\"actionKey\":\"digit\"}],\"actions\":[{\"actionKey\":\"digit\",\"targetContract\":\"screen.dynamic\",\"operation\":\"calc.digit\",\"consented\":true}]}.")] string specJson,
                [Description("Optional dynamic screen id (defaults to spec.screenId or 'main').")] string? screenId = null,
                CancellationToken ct = default) =>
                await InvokeComposeAsync(restrictedSurface, edge, conversation, brainId, specJson, screenId, ct).ConfigureAwait(false),
            new AIFunctionFactoryOptions
            {
                Name = CanonicalScreenTools.ComposeName,
                Description = CanonicalScreenTools.ComposeDescription,
                AdditionalProperties = AgentToolSet.CoreToolProperties,
                SerializerOptions = AgentToolSetJsonContext.Default.Options,
            });

    private static Task<object> InvokeComposeAsync(
        NeuronSurface restrictedSurface, EdgeAuthority? edge, string conversation, string brainId, string specJson, string? screenId, CancellationToken ct)
    {
        if (specJson.TrimStart().StartsWith("<a2ui", StringComparison.OrdinalIgnoreCase))
        {
            var dslTargetId = !string.IsNullOrWhiteSpace(screenId) ? screenId.Trim() : IDynamicScreen.DefaultKey;
            var dslDynamicKey = string.IsNullOrWhiteSpace(brainId) ? dslTargetId : IDynamicScreen.Key(brainId, dslTargetId);
            var dslArgs = $"{{\"dsl\":{QuoteJson(specJson)},\"screenId\":{QuoteJson(dslTargetId)}}}";
            return AgentTools.Marked(edge, conversation, async () =>
            {
                var result = await restrictedSurface.Call(typeof(IDynamicScreen).FullName!, dslDynamicKey, nameof(IDynamicScreen.ComposeDsl), dslArgs, ct).ConfigureAwait(false);
                return result is { } el ? el : new ScreenComposeFallbackResult(true, dslTargetId);
            });
        }

        using var doc = JsonDocument.Parse(specJson);
        if (doc.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new ArgumentException("specJson must be a valid ComposedViewSpec JSON object or <a2ui> Express DSL.", nameof(specJson));
        }

        var specScreenId = doc.RootElement.TryGetProperty("screenId", out var idEl) && idEl.ValueKind == JsonValueKind.String ? idEl.GetString() : null;
        var targetId = !string.IsNullOrWhiteSpace(screenId) ? screenId.Trim() : !string.IsNullOrWhiteSpace(specScreenId) ? specScreenId.Trim() : IDynamicScreen.DefaultKey;
        var dynamicKey = string.IsNullOrWhiteSpace(brainId) ? targetId : IDynamicScreen.Key(brainId, targetId);
        return AgentTools.Marked(edge, conversation, async () =>
        {
            var result = await restrictedSurface.Call(typeof(IDynamicScreen).FullName!, dynamicKey, nameof(IDynamicScreen.Compose), $"{{\"spec\":{specJson}}}", ct).ConfigureAwait(false);
            return result is { } el ? el : new ScreenComposeFallbackResult(true, targetId);
        });
    }

    private static AIFunction CreateListTool(NeuronSurface restrictedSurface, EdgeAuthority? edge, string conversation, string directoryKey)
        => AIFunctionFactory.Create(
            async (CancellationToken ct = default) => await AgentTools.Marked(edge, conversation, async () =>
            {
                var result = await restrictedSurface.Call(typeof(IScreenDirectory).FullName!, directoryKey, nameof(IScreenDirectory.List), "{}", ct).ConfigureAwait(false);
                return result is { } el ? el : Array.Empty<string>();
            }).ConfigureAwait(false),
            new AIFunctionFactoryOptions { Name = CanonicalScreenTools.ListName, Description = CanonicalScreenTools.ListDescription, SerializerOptions = AgentToolSetJsonContext.Default.Options });

    private static AIFunction CreateReadTool(NeuronSurface restrictedSurface, EdgeAuthority? edge, string conversation, string directoryKey)
        => AIFunctionFactory.Create(
            async ([Description("Screen or app id (e.g. 'screen.dynamic', 'calc', 'settings').")] string appId, [Description("Optional instance id (defaults to 'main').")] string instanceId = "main", CancellationToken ct = default) =>
                await AgentTools.Marked(edge, conversation, async () =>
                {
                    var argsJson = $"{{\"appId\":{QuoteJson(appId)},\"instanceId\":{QuoteJson(instanceId)}}}";
                    var result = await restrictedSurface.Call(typeof(IScreenDirectory).FullName!, directoryKey, nameof(IScreenDirectory.Read), argsJson, ct).ConfigureAwait(false);
                    return result is { } el ? el : new ScreenReadFallbackResult(false, appId);
                }).ConfigureAwait(false),
            new AIFunctionFactoryOptions
            {
                Name = CanonicalScreenTools.ReadName,
                Description = CanonicalScreenTools.ReadDescription,
                AdditionalProperties = AgentToolSet.CoreToolProperties,
                SerializerOptions = AgentToolSetJsonContext.Default.Options,
            });

    private static AIFunction CreateActTool(NeuronSurface restrictedSurface, EdgeAuthority? edge, string conversation, string directoryKey)
        => AIFunctionFactory.Create(
            async ([Description("Screen or app id.")] string appId, [Description("Control key to activate.")] string key, [Description("Optional value or action argument.")] string? value = null, [Description("Optional instance id (defaults to 'main').")] string instanceId = "main", CancellationToken ct = default) =>
                await AgentTools.Marked(edge, conversation, async () =>
                {
                    var argsJson = $"{{\"appId\":{QuoteJson(appId)},\"key\":{QuoteJson(key)},\"value\":{QuoteJson(value)},\"instanceId\":{QuoteJson(instanceId)}}}";
                    var result = await restrictedSurface.Call(typeof(IScreenDirectory).FullName!, directoryKey, nameof(IScreenDirectory.Act), argsJson, ct).ConfigureAwait(false);
                    return result is { } el ? el : new ScreenActFallbackResult(true, appId, key);
                }).ConfigureAwait(false),
            new AIFunctionFactoryOptions
            {
                Name = CanonicalScreenTools.ActName,
                Description = CanonicalScreenTools.ActDescription,
                AdditionalProperties = AgentToolSet.CoreToolProperties,
                SerializerOptions = AgentToolSetJsonContext.Default.Options,
            });

    private static string QuoteJson(string? value) => value is null ? "null" : $"\"{JsonEncodedText.Encode(value)}\"";
}

internal sealed record ScreenComposeFallbackResult(bool Ok, string ScreenId);
internal sealed record ScreenReadFallbackResult(bool Found, string AppId);
internal sealed record ScreenActFallbackResult(bool Ok, string AppId, string Key);
internal sealed record ToolSearchMatchResult(string Name, string Description);
