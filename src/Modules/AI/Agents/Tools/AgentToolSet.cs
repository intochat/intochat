using System.Text.Json;
using IntoChat.OS.Access;
using IntoChat.OS.Host.Http.Surface;
using IntoChat.OS.Neurons;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Agents.Tools;

internal static class AgentToolSet
{
    public const string ToolsSearchName = "tools_search";
    public const string ActivateArtCraftStudioName = "artcraft_activate_studio";
    public const string ActivatePassengerIdeName = "passenger_activate_ide";
    public const string ScreenComposeName = CanonicalScreenTools.ComposeName;
    public const string ScreenListName = CanonicalScreenTools.ListName;
    public const string ScreenReadName = CanonicalScreenTools.ReadName;
    public const string ScreenActName = CanonicalScreenTools.ActName;
    public const string CoreToolProperty = "intochat.agent.core";
    public const int LocalModelMaxCoreTools = ToolCatalogFilter.LocalModelMaxCoreTools;
    public const int LocalModelMaxActiveTools = ToolCatalogFilter.LocalModelMaxActiveTools;

    internal static readonly AdditionalPropertiesDictionary CoreToolProperties = new()
    {
        [CoreToolProperty] = true,
    };

    internal static readonly JsonElement EmptyObjectSchema = CreateEmptyObjectSchema();

    public static IReadOnlyList<AIFunction> SelectInitial(
        IReadOnlyList<AIFunction> routableTools,
        string inputText,
        SystemOneHint? fastPath,
        bool hasMetaDiscovery,
        string[]? preferredToolNames = null,
        int? maxActiveTools = null)
        => ToolCatalogFilter.SelectInitial(routableTools, inputText, fastPath, hasMetaDiscovery, preferredToolNames, maxActiveTools);

    public static void CapForLocalModel(List<AITool> activeTools, SystemOneHint? fastPath, int maxTools = LocalModelMaxActiveTools)
        => ToolCatalogFilter.CapForLocalModel(activeTools, fastPath, maxTools);

    public static IReadOnlyList<AIFunction> CreateCoreScreenTools(NeuronSurface restrictedSurface, EdgeAuthority? edge, string conversation)
        => CoreScreenToolFactory.CreateCoreScreenTools(restrictedSurface, edge, conversation);

    public static AIFunction CreateToolsSearchFunction(List<AIFunction> routableTools, List<AITool> activeTools, ChatOptions turnOptions)
        => CoreScreenToolFactory.CreateToolsSearchFunction(routableTools, activeTools, turnOptions);

    public static AIFunction CreateActivateArtCraftStudioFunction(
        NeuronSurface restrictedSurface,
        EdgeAuthority? edge,
        string conversation,
        List<AIFunction> routableTools,
        List<AIFunction> allTools,
        List<AITool> activeTools,
        List<AITool> additionalTools,
        ChatOptions turnOptions,
        ILogger? logger = null)
        => ArtCraftStudioTools.CreateActivateArtCraftStudioFunction(
            restrictedSurface, edge, conversation, routableTools, allTools, activeTools, additionalTools, turnOptions, logger);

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
        => PassengerIdeTools.CreateActivatePassengerIdeFunction(
            restrictedSurface, edge, conversation, routableTools, allTools, activeTools, additionalTools, turnOptions, logger);

    public static IReadOnlyList<AIFunction> RankLexically(IReadOnlyList<AIFunction> pool, string? query, int k = 8, bool requirePositiveScore = false)
        => ToolCatalogFilter.RankLexically(pool, query, k, requirePositiveScore);

    public static IReadOnlyList<AIFunction> Boosted(IReadOnlyList<AIFunction> routed, IReadOnlyList<AIFunction> pool, SystemOneHint? fastPath, string[]? preferredToolNames = null)
        => ToolCatalogFilter.Boosted(routed, pool, fastPath, preferredToolNames);

    public static bool IsWebSearchTool(AIFunction tool)
        => ToolCatalogFilter.IsWebSearchTool(tool);

    public static void WidenFromNeuronsSearch(
        object? result, string serialized, IReadOnlyList<AIFunction> routableTools, List<AITool> activeTools, ChatOptions turnOptions, ChatOptions? contextOptions = null, ILogger? logger = null)
        => ToolSurfaceRouter.WidenFromNeuronsSearch(result, serialized, routableTools, activeTools, turnOptions, contextOptions, logger);

    public static void WidenOperationsForLaunchedApp(
        string launchedAppId, EdgeAuthority? edge, INeuronProxies proxies, string conversation,
        List<AIFunction> routableTools, List<AIFunction> allTools, List<AITool> activeTools, List<AITool> additionalTools,
        ChatOptions turnOptions, ChatOptions? contextOptions = null, ILogger? logger = null)
        => ToolSurfaceRouter.WidenOperationsForLaunchedApp(launchedAppId, edge, proxies, conversation, routableTools, allTools, activeTools, additionalTools, turnOptions, contextOptions, logger);

    private static JsonElement CreateEmptyObjectSchema()
    {
        using var empty = JsonDocument.Parse("""{"type":"object","properties":{}}""");
        return empty.RootElement.Clone();
    }
}
