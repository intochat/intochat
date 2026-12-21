using System.Reflection;
using System.Text;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Components;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using DigitalBrain.Units;
using IntoChat.OS.Modules.Apps;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.AI.Agents.Tools;

internal sealed partial class OperationTool : AIFunction
{
    private const int MaxSummaryLength = 2_000;

    private static readonly HashSet<string> TextProperties = new(StringComparer.OrdinalIgnoreCase)
    {
        "message", "text", "body", "title", "label", "value", "subtitle", "description", "content",
    };

    private readonly ComponentId _componentId;
    private readonly OperationSpec _operation;
    private readonly EdgeAuthority? _edge;
    private readonly INeuronProxies _proxies;
    private readonly string _conversation;
    private readonly string _name;
    private readonly string _description;
    private readonly JsonElement _jsonSchema;
    private readonly ILogger _logger;

    internal OperationTool(
        ComponentId componentId,
        OperationSpec operation,
        string? componentTitle,
        EdgeAuthority? edge,
        INeuronProxies proxies,
        string conversation,
        ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(proxies);
        _componentId = componentId;
        _operation = operation;
        _edge = edge;
        _proxies = proxies;
        _conversation = conversation;
        _logger = logger ?? NullLogger.Instance;
        _name = BuildToolName(componentId.Value, operation.Name);
        _description = string.IsNullOrWhiteSpace(operation.Description) ? $"Run {operation.Name} on {componentTitle ?? componentId.Value}." : operation.Description.Trim();
        _jsonSchema = ParseSchema(operation.ParametersJson, _logger);
    }

    public ComponentId ComponentId => _componentId;
    public OperationSpec Operation => _operation;
    public override string Name => _name;
    public override string Description => _description;
    public override JsonElement JsonSchema => _jsonSchema;

    protected override async ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken)
    {
        var payload = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (arguments is not null) { foreach (var entry in arguments) { payload[entry.Key] = entry.Value; } }
        var argsJson = ContractTool.SerializeArguments(payload);
        return await AgentTools.Marked(_edge, _conversation, async () =>
        {
            var brain = _edge!.Current!.Brain;
            var windowOpenUri = await TryPrepareStudioWindowAsync(brain, payload, cancellationToken).ConfigureAwait(false);
            var screen = _proxies.Get<IScreen>(new NeuronId(brain, _componentId.Value, "default"));
            await screen.Dispatch(new Command(".", ResolveSignalAlias(_operation), BuildSignalPayload(_operation, argsJson))).ConfigureAwait(false);
            var summary = SummarizeView(await screen.Read().ConfigureAwait(false));
            if (string.IsNullOrWhiteSpace(summary))
            {
                return windowOpenUri is null ? new { ok = true } : new { ok = true, windowOpenUri };
            }

            return windowOpenUri is null ? new { ok = true, message = summary } : new { ok = true, message = summary, windowOpenUri };
        }).ConfigureAwait(false);
    }

    internal static string BuildToolName(string componentId, string operationName)
        => AppToolName.For(componentId, operationName);

    private static string ResolveSignalAlias(OperationSpec operation)
        => !string.IsNullOrWhiteSpace(operation.SignalAlias) ? operation.SignalAlias
            : operation.Input is not null ? operation.Input.GetCustomAttribute<SignalAttribute>(inherit: false)?.Alias ?? operation.Input.Name
            : operation.Name;

    private static JsonElement BuildSignalPayload(OperationSpec operation, string argsJson)
    {
        if (operation.Input is not null)
        {
            try
            {
                var signal = RuntimeProtocol.Deserialize(Encoding.UTF8.GetBytes(argsJson), operation.Input)
                    ?? throw new ArgumentException($"Arguments for '{operation.Name}' could not be deserialized.");
                return RuntimeProtocol.SerializeToElement(signal, operation.Input);
            }
            catch (JsonException error)
            {
                throw new ArgumentException($"Invalid arguments for '{operation.Name}': {error.Message}", error);
            }
        }

        using var document = JsonDocument.Parse(argsJson);
        return document.RootElement.Clone();
    }

    private static string? SummarizeView(PublishedView? view)
    {
        if (view is null)
        {
            return null;
        }

        if (FindBannerMessage(view.View) is { Length: > 0 } bannerMessage)
        {
            return Clip(bannerMessage);
        }

        var parts = new List<string>();
        CollectText(view.View, parts);
        return parts.Count == 0 ? null : Clip(string.Join(" | ", parts));
    }

    private static string? FindBannerMessage(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => FindBannerInObject(element),
        JsonValueKind.Array => element.EnumerateArray().Select(FindBannerMessage).FirstOrDefault(static m => m is { Length: > 0 }),
        _ => null,
    };

    private static string? FindBannerInObject(JsonElement obj)
    {
        if (IsBannerObject(obj))
        {
            foreach (var propName in new[] { "message", "body", "text", "description" })
            {
                if (obj.TryGetProperty(propName, out var msgProp) && msgProp.ValueKind == JsonValueKind.String && msgProp.GetString() is { Length: > 0 } msg)
                {
                    return msg;
                }
            }
        }

        return obj.EnumerateObject()
            .Where(static p => p.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
            .Select(static p => FindBannerMessage(p.Value))
            .FirstOrDefault(static m => m is { Length: > 0 });
    }

    private static bool IsBannerObject(JsonElement obj)
        => (obj.TryGetProperty("key", out var keyProp) && keyProp.ValueKind == JsonValueKind.String && string.Equals(keyProp.GetString(), "banner:status", StringComparison.OrdinalIgnoreCase))
            || (obj.TryGetProperty("kind", out var kindProp) && kindProp.ValueKind == JsonValueKind.String && string.Equals(kindProp.GetString(), "banner", StringComparison.OrdinalIgnoreCase));

    private static void CollectText(JsonElement element, List<string> parts)
    {
        if (parts.Count >= 24)
        {
            return;
        }

        if (element.ValueKind == JsonValueKind.Object)
        {
            CollectObjectText(element, parts);
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                CollectText(item, parts);
            }
        }
    }

    private static void CollectObjectText(JsonElement element, List<string> parts)
    {
        foreach (var prop in element.EnumerateObject())
        {
            if (prop.Value.ValueKind == JsonValueKind.String && TextProperties.Contains(prop.Name))
            {
                var text = prop.Value.GetString();
                if (!string.IsNullOrWhiteSpace(text))
                {
                    parts.Add(text.Trim());
                }
            }
            else if (prop.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
            {
                CollectText(prop.Value, parts);
            }
        }
    }

    private static string Clip(string text) => text.Length <= MaxSummaryLength ? text : text[..MaxSummaryLength];

    private static JsonElement ParseSchema(string? parametersJson, ILogger? logger = null)
    {
        var log = logger ?? NullLogger.Instance;
        if (!string.IsNullOrWhiteSpace(parametersJson))
        {
            try
            {
                using var document = JsonDocument.Parse(parametersJson);
                if (document.RootElement.ValueKind == JsonValueKind.Object)
                {
                    return document.RootElement.Clone();
                }
            }
            catch (JsonException error)
            {
                WarnInvalidParameterSchema(log, error);
            }
        }

        using var fallback = JsonDocument.Parse("""{"type":"object","properties":{}}""");
        return fallback.RootElement.Clone();
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "operation tool parameter schema is not JSON")]
    private static partial void WarnInvalidParameterSchema(ILogger logger, Exception exception);
}
