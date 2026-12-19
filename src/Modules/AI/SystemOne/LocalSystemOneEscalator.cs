using System.Globalization;
using System.Text;
using System.Text.Json;
using DigitalBrain;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.AI.SystemOne;

internal static partial class LocalSystemOneEscalator
{
    private const string SystemPrompt =
        "You are a fast, deterministic decision classifier. "
        + "Return ONLY a single JSON object mapping each question key to its answer. "
        + "Do not include markdown fences or explanations. "
        + "For choice questions return {\"choice\":\"<exact option key>\",\"confidence\":0.0-1.0}. "
        + "For score questions return {\"score\":0.0-1.0,\"confidence\":0.0-1.0}. "
        + "For noul questions return {\"noul\":0.0-1.0}.";

    internal static async Task<SystemOneResult?> TryAskAsync(
        IServiceProvider? services,
        BrainId brain,
        SystemOneRequest request,
        CancellationToken ct,
        ILogger? logger = null)
    {
        if (services is null || request.Questions.Count == 0)
        {
            return null;
        }

        using var resolved = await ResolveClassifierClientAsync(services, brain, ct).ConfigureAwait(false);
        if (resolved is null)
        {
            return null;
        }

        var log = logger ?? NullLogger.Instance;
        InferenceResult? last = null;
        IReadOnlyDictionary<string, JsonElement> reply;
        try
        {
            reply = await ModelReply.Ask(
                resolved.GenerateAsync,
                resolved.Descriptor,
                [new AiMessage("system", [new AiText(SystemPrompt)]), new AiMessage("user", [new AiText(BuildPrompt(request))])],
                SystemOneJson.Default.DictionaryStringJsonElement,
                maxCorrections: 0,
                ct,
                options: resolved.Descriptor.Temperature == CapabilitySupport.Supported ? new InferenceOptions(Temperature: 0f) : null,
                observe: result => last = result).ConfigureAwait(false);
        }
        catch (InvalidDataException error)
        {
            WarnMalformedOutput(log, error);
            reply = new Dictionary<string, JsonElement>();
        }

        return new SystemOneResult(
            last?.Model ?? resolved.Descriptor.Model,
            ParseAnswers(reply, request.Questions),
            (int)(last?.Usage?.InputTokens ?? 0),
            (int)(last?.Usage?.OutputTokens ?? 0));
    }

    internal static string BuildPrompt(SystemOneRequest request)
    {
        var sb = new StringBuilder().Append("STATE:\n").AppendLine(request.State).AppendLine("\nQUESTIONS:");
        foreach (var (key, question) in request.Questions)
        {
            sb.Append("- ").Append(key).Append(": ");
            switch (question)
            {
                case SystemOneQuestion.Choice choice:
                    sb.Append("choice [").Append(string.Join(", ", choice.Criteria.Keys)).Append("] | ").AppendLine(choice.Instructions);
                    break;
                case SystemOneQuestion.Score score:
                    sb.Append("score [").Append(string.Join(", ", score.Criteria)).Append("] | ").AppendLine(score.Instructions);
                    break;
                case SystemOneQuestion.Noul noul:
                    sb.Append("noul | ").AppendLine(noul.Instructions);
                    break;
            }
        }

        return sb.ToString();
    }

    internal static Dictionary<string, SystemOneAnswer> ParseAnswers(
        IReadOnlyDictionary<string, JsonElement> reply,
        IReadOnlyDictionary<string, SystemOneQuestion> questions)
    {
        var result = new Dictionary<string, SystemOneAnswer>(StringComparer.Ordinal);
        foreach (var (key, question) in questions)
        {
            if (!reply.TryGetValue(key, out var elem)) { continue; }
            if (TryParseAnswer(question, elem) is { } parsed) { result[key] = parsed; }
        }

        return result;
    }

    private static async Task<IModelRoleClient?> ResolveClassifierClientAsync(IServiceProvider services, BrainId brain, CancellationToken ct)
    {
        var roleClients = services.GetService<IModelRoleClients>();
        try
        {
            return roleClients is not null
                ? await roleClients.ResolveAsync(brain, ModelRole.Fast, ct: ct).ConfigureAwait(false)
                : await ModelCatalog.ResolveRoleClientAsync(services, brain, ModelRole.Fast, ct: ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is NoProviderConfiguredException or ProviderUnavailableException or InvalidOperationException)
        {
            return await TryResolveFallbackChatClientAsync(services, roleClients, brain, ct).ConfigureAwait(false);
        }
    }

    private static async Task<IModelRoleClient?> TryResolveFallbackChatClientAsync(
        IServiceProvider services,
        IModelRoleClients? roleClients,
        BrainId brain,
        CancellationToken ct)
    {
        try
        {
            return roleClients is not null
                ? await roleClients.ResolveAsync(brain, ModelRole.Chat, ct: ct).ConfigureAwait(false)
                : await ModelCatalog.ResolveRoleClientAsync(services, brain, ModelRole.Chat, ct: ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is NoProviderConfiguredException or ProviderUnavailableException or InvalidOperationException)
        {
            return null;
        }
    }

    private static SystemOneAnswer? TryParseAnswer(SystemOneQuestion question, JsonElement elem) => question switch
    {
        SystemOneQuestion.Choice choice => ParseChoiceAnswer(choice, elem),
        SystemOneQuestion.Score => ParseScoreAnswer(elem),
        SystemOneQuestion.Noul => ParseNoulAnswer(elem),
        _ => null,
    };

    private static SystemOneAnswer.Choice? ParseChoiceAnswer(SystemOneQuestion.Choice choice, JsonElement elem)
    {
        var picked = elem.ValueKind == JsonValueKind.String ? elem.GetString() : TryGetString(elem, "choice") ?? TryGetString(elem, "value");
        if (string.IsNullOrWhiteSpace(picked) || !choice.Criteria.ContainsKey(picked)) { return null; }
        var conf = Math.Clamp(TryGetDouble(elem, "confidence") ?? 0.75, 0.0, 1.0);
        return new SystemOneAnswer.Choice(picked, new Dictionary<string, double>(StringComparer.Ordinal) { [picked] = conf }, conf);
    }

    private static SystemOneAnswer.Score? ParseScoreAnswer(JsonElement elem)
    {
        var val = elem.ValueKind == JsonValueKind.Number ? elem.GetDouble() : TryGetDouble(elem, "score") ?? TryGetDouble(elem, "value");
        if (val is null) { return null; }
        return new SystemOneAnswer.Score(val.Value, [], Math.Clamp(TryGetDouble(elem, "confidence") ?? 0.75, 0.0, 1.0));
    }

    private static SystemOneAnswer.Noul? ParseNoulAnswer(JsonElement elem)
    {
        var val = elem.ValueKind switch
        {
            JsonValueKind.Number => elem.GetDouble(),
            JsonValueKind.True => 1.0,
            JsonValueKind.False => 0.0,
            _ => TryGetDouble(elem, "noul") ?? TryGetDouble(elem, "value"),
        };
        return val is null ? null : new SystemOneAnswer.Noul(Math.Clamp(val.Value, 0.0, 1.0));
    }

    private static string? TryGetString(JsonElement elem, string prop)
        => elem.ValueKind == JsonValueKind.Object && elem.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static double? TryGetDouble(JsonElement elem, string prop)
    {
        if (elem.ValueKind != JsonValueKind.Object || !elem.TryGetProperty(prop, out var v)) { return null; }
        if (v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d)) { return d; }
        return v.ValueKind == JsonValueKind.String && double.TryParse(v.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ? parsed : null;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "malformed System One escalation output")]
    private static partial void WarnMalformedOutput(ILogger logger, Exception exception);
}
