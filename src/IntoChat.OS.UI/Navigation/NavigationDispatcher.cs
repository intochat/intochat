using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Text;
using System.Text.Json;
using DigitalBrain.Invocation;

namespace IntoChat.OS.UI.Dispatch;

internal static class NavigationDispatcher
{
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
        var argsType = target.NavigationArgsType;
        var argsValue = DeserializeArgs(argsJson, input, argsType);
        return target.DispatchNavigationJsonAsync(argsValue, fromNeuron, transition, correlationId, cancellationToken);
    }

    [UnconditionalSuppressMessage("Trimming", "IL2072", Justification = "INavigatedTo<TArgs> constrains TArgs with DynamicallyAccessedMembers(PublicConstructors | PublicProperties).")]
    private static object? DeserializeArgs(
        string? argsJson,
        string? input,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicProperties)] Type argsType)
    {
        if (argsType == typeof(string))
        {
            if (!string.IsNullOrEmpty(argsJson))
            {
                return ExtractScalarString(argsJson.Trim());
            }

            return input ?? string.Empty;
        }

        var trimmedJson = argsJson?.Trim();
        if (!string.IsNullOrEmpty(trimmedJson))
        {
            if (trimmedJson.StartsWith('{'))
            {
                if (string.Equals(trimmedJson, "{}", StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(input))
                {
                    return CoercePlainInput(input.Trim(), argsType);
                }

                var parsed = DeserializeJson(trimmedJson, argsType);
                return !string.IsNullOrWhiteSpace(input)
                    ? MergeFallbackInput(parsed, input.Trim(), argsType)
                    : parsed;
            }

            var scalar = ExtractScalarString(trimmedJson);
            if (!string.IsNullOrWhiteSpace(scalar))
            {
                return CoercePlainInput(scalar, argsType);
            }

            if (!string.IsNullOrWhiteSpace(input))
            {
                return CoercePlainInput(input.Trim(), argsType);
            }

            return DeserializeJson("{}", argsType);
        }

        if (!string.IsNullOrWhiteSpace(input))
        {
            return CoercePlainInput(input.Trim(), argsType);
        }

        return DeserializeJson("{}", argsType);
    }

    private static object? DeserializeJson(string json, Type argsType)
        => RuntimeProtocol.Deserialize(Encoding.UTF8.GetBytes(json), argsType);

    private static string ExtractScalarString(string trimmed)
    {
        if (string.Equals(trimmed, "null", StringComparison.Ordinal))
        {
            return string.Empty;
        }

        if (trimmed.StartsWith('"'))
        {
            try
            {
                using var doc = JsonDocument.Parse(trimmed);
                return doc.RootElement.ValueKind == JsonValueKind.String
                    ? doc.RootElement.GetString() ?? string.Empty
                    : string.Empty;
            }
            catch (JsonException)
            {
                return trimmed.Trim('"');
            }
        }

        return trimmed;
    }

    private static object? CoercePlainInput(
        string rawInput,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type argsType)
    {
        var clean = rawInput.Trim();
        if (clean.Length == 0)
        {
            return DeserializeJson("{}", argsType);
        }

        if (argsType == typeof(BrowserNavArgs))
        {
            if ((clean.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                    || clean.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                && Uri.TryCreate(clean, UriKind.Absolute, out var uri)
                && string.IsNullOrEmpty(uri.AbsolutePath.Trim('/'))
                && string.IsNullOrEmpty(uri.Fragment))
            {
                return new BrowserNavArgs(BaseUrl: clean);
            }

            return new BrowserNavArgs(Route: clean);
        }

        if (argsType == typeof(StudioNavArgs))
        {
            if (IsCandidateToken(clean))
            {
                return new StudioNavArgs(CandidateId: clean);
            }

            if (IsStudioLensKeyword(clean))
            {
                return new StudioNavArgs(Lens: clean, Mode: clean);
            }

            if (IsExplicitStudioTarget(clean))
            {
                return new StudioNavArgs(TargetId: clean);
            }

            return new StudioNavArgs(TargetId: clean, FlowId: clean);
        }

        if (argsType == typeof(TasksNavArgs))
        {
            var lower = clean.ToLowerInvariant();
            if (lower is "board" or "kanban" or "table" or "list" or "approvals" or "confirmations")
            {
                var tab = lower switch
                {
                    "kanban" => "board",
                    "list" => "table",
                    "confirmations" => "approvals",
                    _ => lower,
                };
                return new TasksNavArgs(Tab: tab);
            }

            if (clean.StartsWith("confirm:", StringComparison.OrdinalIgnoreCase)
                || clean.StartsWith("confirmation:", StringComparison.OrdinalIgnoreCase))
            {
                var id = clean[(clean.IndexOf(':', StringComparison.Ordinal) + 1)..].Trim();
                return new TasksNavArgs(Tab: "approvals", ConfirmationId: id.Length > 0 ? id : null);
            }

            if (clean.StartsWith("draft:", StringComparison.OrdinalIgnoreCase))
            {
                var id = clean["draft:".Length..].Trim();
                return new TasksNavArgs(Tab: "approvals", DraftPreviewId: id.Length > 0 ? id : null);
            }

            return new TasksNavArgs(FlowId: clean);
        }

        if (argsType == typeof(InoNavArgs))
        {
            if (clean.StartsWith("conversation:", StringComparison.OrdinalIgnoreCase)
                || clean.StartsWith("chat:", StringComparison.OrdinalIgnoreCase))
            {
                var id = clean[(clean.IndexOf(':', StringComparison.Ordinal) + 1)..].Trim();
                return new InoNavArgs(ConversationId: id.Length > 0 ? id : null);
            }

            if (clean.StartsWith("focus:", StringComparison.OrdinalIgnoreCase)
                || clean.StartsWith("node:", StringComparison.OrdinalIgnoreCase))
            {
                return new InoNavArgs(FocusTarget: clean);
            }

            return new InoNavArgs(Prompt: clean);
        }

        if (argsType == typeof(SettingsNavArgs))
        {
            if (clean.Contains('/', StringComparison.Ordinal))
            {
                var parts = clean.Split('/', 2, StringSplitOptions.TrimEntries);
                var section = parts.Length > 0 && parts[0].Length > 0 ? parts[0] : null;
                var subPage = parts.Length > 1 && parts[1].Length > 0 ? parts[1] : null;
                return new SettingsNavArgs(Section: section, SubPage: subPage);
            }

            return new SettingsNavArgs(Section: clean);
        }

        var ctors = argsType.GetConstructors(BindingFlags.Public | BindingFlags.Instance);
        if (ctors.Length > 0)
        {
            var parameters = ctors[0].GetParameters();
            if (parameters.Length > 0
                && parameters[0].ParameterType == typeof(string)
                && parameters.Skip(1).All(p => p.HasDefaultValue))
            {
                var ctorArgs = new object?[parameters.Length];
                ctorArgs[0] = clean;
                for (var i = 1; i < parameters.Length; i++)
                {
                    ctorArgs[i] = parameters[i].DefaultValue;
                }

                return ctors[0].Invoke(ctorArgs);
            }
        }

        return DeserializeJson("{}", argsType);
    }

    private static object? MergeFallbackInput(
        object? parsed,
        string cleanInput,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type argsType)
        => parsed switch
        {
            BrowserNavArgs { Section: null, TraceId: null, GrainFilter: null, Route: null, BaseUrl: null } => CoercePlainInput(cleanInput, argsType),
            StudioNavArgs { TargetId: null, Lens: null, FlowId: null, CandidateId: null, FilePath: null, Mode: null } => CoercePlainInput(cleanInput, argsType),
            TasksNavArgs { FlowId: null, Tab: null, ConfirmationId: null, DraftPreviewId: null } => CoercePlainInput(cleanInput, argsType),
            InoNavArgs { Prompt: null, ConversationId: null, FocusTarget: null } => CoercePlainInput(cleanInput, argsType),
            SettingsNavArgs { Section: null, SubPage: null, Sheet: null, SearchQuery: null } => CoercePlainInput(cleanInput, argsType),
            _ => parsed,
        };

    private static bool IsCandidateToken(string candidate)
    {
        if (candidate.Length is < 2 or > 5 || candidate[0] is not ('w' or 'W'))
        {
            return false;
        }

        for (var i = 1; i < candidate.Length; i++)
        {
            if (!char.IsAsciiDigit(candidate[i]))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsStudioLensKeyword(string candidate)
        => candidate.ToLowerInvariant() is "flow" or "plan" or "code" or "changes" or "verify" or "pr" or "brain" or "state" or "source" or "signals";

    private static bool IsExplicitStudioTarget(string candidate)
        => candidate.StartsWith("trace/", StringComparison.OrdinalIgnoreCase)
            || candidate.StartsWith("trace:", StringComparison.OrdinalIgnoreCase)
            || candidate.StartsWith("node:", StringComparison.OrdinalIgnoreCase)
            || candidate.StartsWith("unit:", StringComparison.OrdinalIgnoreCase)
            || candidate.StartsWith("pulse:", StringComparison.OrdinalIgnoreCase)
            || candidate.StartsWith("edge:", StringComparison.OrdinalIgnoreCase)
            || candidate.StartsWith("app.", StringComparison.OrdinalIgnoreCase);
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
