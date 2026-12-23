using System.ComponentModel;
using System.Text.Json;
using IntoChat.Access;
using IntoChat.Host.Http.Surface;
using IntoChat.Modules.Flutter.Screens;
using Microsoft.Extensions.AI;

namespace IntoChat.Modules.AI.Agents.Tools;

internal static class CoreScreenToolFactory
{
    public static IReadOnlyList<AIFunction> CreateCoreScreenTools(NeuronSurface restrictedSurface, CallerAuthority? edge, string conversation)
    {
        var brainId = BrainExtensions.BrainOf(conversation);
        var directoryKey = string.IsNullOrWhiteSpace(brainId) ? IScreenDirectory.DefaultKey : IScreenDirectory.Key(brainId);
        return
        [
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

    private static AIFunction CreateListTool(NeuronSurface restrictedSurface, CallerAuthority? edge, string conversation, string directoryKey)
        => AIFunctionFactory.Create(
            async (CancellationToken ct = default) => await AgentTools.Marked(edge, conversation, async () =>
            {
                var result = await restrictedSurface.Call(typeof(IScreenDirectory).FullName!, directoryKey, nameof(IScreenDirectory.List), "{}", ct).ConfigureAwait(false);
                return result is { } el ? el : Array.Empty<string>();
            }).ConfigureAwait(false),
            new AIFunctionFactoryOptions { Name = CanonicalScreenTools.ListName, Description = CanonicalScreenTools.ListDescription, SerializerOptions = AgentToolSetJsonContext.Default.Options });

    private static AIFunction CreateReadTool(NeuronSurface restrictedSurface, CallerAuthority? edge, string conversation, string directoryKey)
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

    private static AIFunction CreateActTool(NeuronSurface restrictedSurface, CallerAuthority? edge, string conversation, string directoryKey)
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
