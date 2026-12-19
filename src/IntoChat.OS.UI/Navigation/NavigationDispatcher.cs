using System.Collections.Frozen;
using System.Text;
using System.Text.Json;
using DigitalBrain.Invocation;

namespace IntoChat.OS.UI.Dispatch;

internal static class NavigationDispatcher
{
    private static readonly FrozenDictionary<Type, Func<string, object?>> RouteFactories =
        new Dictionary<Type, Func<string, object?>>
        {
            [typeof(BrowserNavArgs)] = static s => BrowserNavArgs.FromInput(s),
            [typeof(StudioNavArgs)] = static s => StudioNavArgs.FromInput(s),
            [typeof(TasksNavArgs)] = static s => TasksNavArgs.FromInput(s),
            [typeof(InoNavArgs)] = static s => InoNavArgs.FromInput(s),
            [typeof(SettingsNavArgs)] = static s => SettingsNavArgs.FromInput(s),
        }.ToFrozenDictionary();

    public static Task InvokeJsonAsync(
        INavigatedToJsonTarget target,
        string? argsJson,
        string? fromNeuron,
        string transition,
        string? correlationId,
        CancellationToken cancellationToken,
        string? input = null)
    {
        ArgumentNullException.ThrowIfNull(target);
        var argsValue = DeserializeArgs(argsJson, input, target.NavigationArgsType);
        return target.DispatchNavigationJsonAsync(argsValue, fromNeuron, transition, correlationId, cancellationToken);
    }

    private static object? DeserializeArgs(string? argsJson, string? input, Type argsType)
    {
        if (argsType == typeof(string))
        {
            return !string.IsNullOrEmpty(argsJson) ? ExtractScalarString(argsJson.Trim()) : (input ?? string.Empty);
        }

        var trimmedJson = argsJson?.Trim();
        if (!string.IsNullOrEmpty(trimmedJson))
        {
            return DeserializeFromPayload(trimmedJson, input, argsType);
        }

        return !string.IsNullOrWhiteSpace(input)
            ? CoercePlainInput(input.Trim(), argsType)
            : DeserializeJson("{}", argsType);
    }

    private static object? DeserializeFromPayload(string trimmedJson, string? input, Type argsType)
    {
        if (trimmedJson.StartsWith('{'))
        {
            if (string.Equals(trimmedJson, "{}", StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(input))
            {
                return CoercePlainInput(input.Trim(), argsType);
            }
            var parsed = DeserializeJson(trimmedJson, argsType);
            return !string.IsNullOrWhiteSpace(input) ? MergeFallbackInput(parsed, input.Trim(), argsType) : parsed;
        }

        var scalar = ExtractScalarString(trimmedJson);
        if (!string.IsNullOrWhiteSpace(scalar)) { return CoercePlainInput(scalar, argsType); }
        return !string.IsNullOrWhiteSpace(input) ? CoercePlainInput(input.Trim(), argsType) : DeserializeJson("{}", argsType);
    }

    private static object? DeserializeJson(string json, Type argsType)
        => RuntimeProtocol.Deserialize(Encoding.UTF8.GetBytes(json), argsType);

    private static string ExtractScalarString(string trimmed)
    {
        if (string.Equals(trimmed, "null", StringComparison.Ordinal)) { return string.Empty; }
        if (!trimmed.StartsWith('"')) { return trimmed; }
        try
        {
            using var doc = JsonDocument.Parse(trimmed);
            return doc.RootElement.ValueKind == JsonValueKind.String ? doc.RootElement.GetString() ?? string.Empty : string.Empty;
        }
        catch (JsonException)
        {
            return trimmed.Trim('"');
        }
    }

    private static object? CoercePlainInput(string rawInput, Type argsType)
    {
        var clean = rawInput.Trim();
        if (clean.Length == 0) { return DeserializeJson("{}", argsType); }
        return RouteFactories.TryGetValue(argsType, out var factory) ? factory(clean) : DeserializeJson("{}", argsType);
    }

    private static object? MergeFallbackInput(object? parsed, string cleanInput, Type argsType)
        => parsed switch
        {
            BrowserNavArgs { Section: null, TraceId: null, GrainFilter: null, Route: null, BaseUrl: null } => CoercePlainInput(cleanInput, argsType),
            StudioNavArgs { TargetId: null, Lens: null, FlowId: null, CandidateId: null, FilePath: null, Mode: null } => CoercePlainInput(cleanInput, argsType),
            TasksNavArgs { FlowId: null, Tab: null, ConfirmationId: null, DraftPreviewId: null } => CoercePlainInput(cleanInput, argsType),
            InoNavArgs { Prompt: null, ConversationId: null, FocusTarget: null } => CoercePlainInput(cleanInput, argsType),
            SettingsNavArgs { Section: null, SubPage: null, Sheet: null, SearchQuery: null } => CoercePlainInput(cleanInput, argsType),
            _ => parsed,
        };
}

internal sealed class NavigationDispatchTable(bool hasTarget)
{
    public static NavigationDispatchTable Build(Type screenType)
        => new(typeof(INavigatedToJsonTarget).IsAssignableFrom(screenType));

    public Task InvokeJsonAsync(
        object screen,
        string? argsJson,
        string? fromNeuron,
        string transition,
        string? correlationId,
        CancellationToken cancellationToken,
        string? input = null)
        => hasTarget && screen is INavigatedToJsonTarget target
            ? NavigationDispatcher.InvokeJsonAsync(target, argsJson, fromNeuron, transition, correlationId, cancellationToken, input)
            : Task.CompletedTask;
}
