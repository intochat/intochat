using System.ComponentModel;
using System.Text.Json;
using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Runtime.Http.Surface;
using IntoChat.OS.Modules.ArtCraft;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.AI.Agents.Tools;

internal static partial class ArtCraftStudioTools
{
    private const int MaxActivatedStudioTools = 32;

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
        => AIFunctionFactory.Create(
            async (
                [Description("ArtCraft studio identifier (e.g. 'figcraft', 'vectorcraft', 'photocraft', 'filmcraft', 'effectcraft', 'designcraft', 'cadcraft', 'materialcraft', 'texturecraft', 'soundcraft', 'deckcraft', 'pdfcraft', 'wordcraft', 'gridcraft', 'lightcraft').")] string studio,
                [Description("Optional English keyword filter to narrow large studios like lightcraft or pdfcraft (e.g. 'export svg', 'create node', 'crop'). Leave empty for normal studios like figcraft or vectorcraft.")] string? filter = null,
                CancellationToken ct = default) =>
                await ActivateStudioAsync(restrictedSurface, edge, conversation, studio, filter, routableTools, allTools, activeTools, additionalTools, turnOptions, logger, ct).ConfigureAwait(false),
            new AIFunctionFactoryOptions
            {
                Name = AgentToolSet.ActivateArtCraftStudioName,
                Description = "Connect an ArtCraft creative studio (figcraft, vectorcraft, photocraft, etc.) and enable its native MCP tools.",
                AdditionalProperties = AgentToolSet.CoreToolProperties,
                SerializerOptions = AgentToolSetJsonContext.Default.Options,
            });

    private static async Task<ArtCraftActivateStudioResult> ActivateStudioAsync(
        NeuronSurface restrictedSurface,
        EdgeAuthority? edge,
        string conversation,
        string studio,
        string? filter,
        List<AIFunction> routableTools,
        List<AIFunction> allTools,
        List<AITool> activeTools,
        List<AITool> additionalTools,
        ChatOptions turnOptions,
        ILogger? logger,
        CancellationToken ct)
    {
        var studioId = StudioId.Parse(studio);
        var brainId = BrainKey.BrainOf(conversation);
        var studioKey = string.IsNullOrWhiteSpace(brainId) ? "artcraft" : $"{brainId}/artcraft";
        var openArgs = JsonSerializer.Serialize(new ArtCraftOpenStudioArgs(studioId.Value), AiModulePascalJsonContext.Default.ArtCraftOpenStudioArgs);

        await AgentTools.Marked(edge, conversation, async () =>
        {
            var result = await restrictedSurface.Call(typeof(IArtCraftStudio).FullName!, studioKey, nameof(IArtCraftStudio.Open), openArgs, ct).ConfigureAwait(false);
            return result is { } el ? el : string.Empty;
        }).ConfigureAwait(false);

        var loaded = await ToolSourceTools.ForKeys(restrictedSurface, [$"{brainId}/connection/mcp/{studioId.Value}"], edge, conversation, ct, logger).ConfigureAwait(false);
        if (loaded.Count == 0)
        {
            loaded = await LoadDirectStudioToolsAsync(restrictedSurface, edge, conversation, studioKey, studioId.Value, filter, ct, logger).ConfigureAwait(false);
        }

        var selected = loaded.Count <= MaxActivatedStudioTools ? loaded
            : string.IsNullOrWhiteSpace(filter) ? loaded.Take(MaxActivatedStudioTools).ToArray()
            : ToolCatalogFilter.RankLexically(loaded, filter, MaxActivatedStudioTools);

        ToolSurfaceRouter.AddWidenedTools(selected, routableTools, allTools, activeTools, additionalTools, turnOptions, FunctionInvokingChatClient.CurrentContext?.Options);
        return new ArtCraftActivateStudioResult(
            studioId.Value, studioId.Descriptor.Title, studioId.Descriptor.StaticWebPath, loaded.Count, selected.Count,
            selected.Select(static f => new ToolSearchMatchResult(f.Name, f.Description)).ToArray());
    }

    private static async Task<IReadOnlyList<AIFunction>> LoadDirectStudioToolsAsync(
        NeuronSurface restrictedSurface,
        EdgeAuthority? edge,
        string conversation,
        string studioKey,
        string studioApp,
        string? filter,
        CancellationToken ct,
        ILogger? logger)
    {
        var log = logger ?? NullLogger.Instance;
        var listArgs = JsonSerializer.Serialize(new ArtCraftListStudioToolsArgs(studioApp, string.IsNullOrWhiteSpace(filter) ? null : filter), AiModulePascalJsonContext.Default.ArtCraftListStudioToolsArgs);
        JsonElement? rawList = null;
        try
        {
            await AgentTools.Marked(edge, conversation, async () =>
            {
                rawList = await restrictedSurface.Call(typeof(IArtCraftStudio).FullName!, studioKey, nameof(IArtCraftStudio.ListTools), listArgs, ct).ConfigureAwait(false);
                return rawList is { } el ? el : string.Empty;
            }).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            WarnListingDirectStudioTools(log, ex, studioApp);
            return [];
        }

        return rawList is not { ValueKind: JsonValueKind.Array } arr
            ? []
            : arr.EnumerateArray().Where(static e => e.ValueKind == JsonValueKind.Object)
                .Select(entry => BuildDirectStudioFunction(entry, restrictedSurface, edge, conversation, studioKey, studioApp))
                .OfType<AIFunction>()
                .ToArray();
    }

    private static DirectArtCraftStudioFunction? BuildDirectStudioFunction(
        JsonElement entry, NeuronSurface surface, EdgeAuthority? edge, string conversation, string studioKey, string studioApp)
    {
        var rawName = ToolSourceSchemaHelper.GetString(entry, "name", "Name");
        if (string.IsNullOrWhiteSpace(rawName))
        {
            return null;
        }

        var desc = ToolSourceSchemaHelper.GetString(entry, "description", "Description") ?? string.Empty;
        var schema = ParseObjectSchema(ToolSourceSchemaHelper.GetString(entry, "inputSchema", "InputSchema"));
        return new DirectArtCraftStudioFunction(surface, edge, conversation, studioKey, studioApp, rawName, ToolSourceTools.NameOf(studioApp, rawName), desc, schema);
    }

    private static JsonElement ParseObjectSchema(string? raw)
    {
        if (!string.IsNullOrWhiteSpace(raw))
        {
            try
            {
                using var doc = JsonDocument.Parse(raw);
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    return doc.RootElement.Clone();
                }
            }
            catch (JsonException)
            {
                return AgentToolSet.EmptyObjectSchema;
            }
        }

        return AgentToolSet.EmptyObjectSchema;
    }

    private sealed class DirectArtCraftStudioFunction(
        NeuronSurface restrictedSurface, EdgeAuthority? edge, string conversation, string studioKey, string studioApp,
        string rawToolName, string functionName, string description, JsonElement jsonSchema) : AIFunction
    {
        public override string Name => functionName;
        public override string Description => description;
        public override JsonElement JsonSchema => jsonSchema;

        protected override async ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken)
        {
            var dict = new Dictionary<string, object?>(StringComparer.Ordinal);
            if (arguments is not null)
            {
                foreach (var kv in arguments)
                {
                    dict[kv.Key] = kv.Value;
                }
            }

            var runPayload = JsonSerializer.Serialize(
                new ArtCraftRunStudioToolArgs(studioApp, rawToolName, ContractTool.SerializeArguments(dict)),
                AiModulePascalJsonContext.Default.ArtCraftRunStudioToolArgs);

            return await AgentTools.Marked(edge, conversation, async () =>
            {
                var raw = await restrictedSurface.Call(typeof(IArtCraftStudio).FullName!, studioKey, nameof(IArtCraftStudio.RunTool), runPayload, cancellationToken).ConfigureAwait(false);
                return raw is { } el ? el : string.Empty;
            }).ConfigureAwait(false);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "listing direct native studio tools for {studioApp}")]
    private static partial void WarnListingDirectStudioTools(ILogger logger, Exception exception, string studioApp);
}

internal sealed record ArtCraftActivateStudioResult(
    string Studio,
    string Title,
    string WebUrl,
    int TotalStudioTools,
    int ActivatedCount,
    ToolSearchMatchResult[] ActivatedTools);
