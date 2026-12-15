using System.Globalization;
using DigitalBrain;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.AI.SystemOne;

// Local System-2 fallback for SystemOneNeuron when VENN abstains and no hosted TypeSafe
// endpoint is configured. Uses the brain's already-loaded chat model (e.g. gemma4:12b)
// through IModelRoleClients (MEAI IChatClient) with a compact JSON-only decision prompt so System One works out-of-the-box on Day 1.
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

        var log = logger ?? NullLogger.Instance;

        IModelRoleClient? resolved = null;
        try
        {
            var roleClients = services.GetService<IModelRoleClients>();
            try
            {
                resolved = roleClients is not null
                    ? await roleClients.ResolveAsync(brain, ModelRole.Fast, ct: ct).ConfigureAwait(false)
                    : await ModelCatalog.ResolveRoleClientAsync(services, brain, ModelRole.Fast, ct: ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is NoProviderConfiguredException or ProviderUnavailableException or InvalidOperationException)
            {
                resolved = null;
            }

            resolved ??= roleClients is not null
                ? await roleClients.ResolveAsync(brain, ModelRole.Chat, ct: ct).ConfigureAwait(false)
                : await ModelCatalog.ResolveRoleClientAsync(services, brain, ModelRole.Chat, ct: ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is NoProviderConfiguredException or ProviderUnavailableException or InvalidOperationException)
        {
            resolved?.Dispose();
            return null;
        }

        using (resolved)
        {
            InferenceResult? last = null;
            IReadOnlyDictionary<string, JsonElement> reply;
            try
            {
                // A classifier is not asked twice: a reply it cannot read leaves the questions unanswered.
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
                Warn_malformed_System_One_escalation_outp(log, error);
                reply = new Dictionary<string, JsonElement>();
            }

            var answers = ParseAnswers(reply, request.Questions);
            return new SystemOneResult(
                last?.Model ?? resolved.Descriptor.Model,
                answers,
                (int)(last?.Usage?.InputTokens ?? 0),
                (int)(last?.Usage?.OutputTokens ?? 0));
        }
    }

    internal static string BuildPrompt(SystemOneRequest request)
    {
        var sb = new StringBuilder();
        sb.AppendLine("State:");
        sb.AppendLine(request.State);
        sb.AppendLine();
        sb.AppendLine("Questions:");
        foreach (var (key, question) in request.Questions)
        {
            sb.Append("- ").Append(key).Append(": ");
            switch (question)
            {
                case SystemOneQuestion.Choice choice:
                    sb.Append("choice | ").Append(choice.Instructions).Append(" | options: ");
                    var first = true;
                    foreach (var (opt, desc) in choice.Criteria)
                    {
                        if (!first) { sb.Append(", "); }
                        first = false;
                        sb.Append(opt);
                        if (!string.IsNullOrWhiteSpace(desc))
                        {
                            sb.Append(" (").Append(desc).Append(')');
                        }
                    }
                    sb.AppendLine();
                    break;
                case SystemOneQuestion.Score score:
                    sb.Append("score | ").Append(score.Instructions);
                    if (score.Criteria.Length > 0)
                    {
                        sb.Append(" | criteria: ").Append(string.Join(", ", score.Criteria));
                    }
                    sb.AppendLine();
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
            if (!reply.TryGetValue(key, out var elem))
            {
                continue;
            }

            switch (question)
            {
                case SystemOneQuestion.Choice choice:
                    {
                        var picked = elem.ValueKind == JsonValueKind.String
                            ? elem.GetString()
                            : TryGetString(elem, "choice") ?? TryGetString(elem, "value");
                        if (string.IsNullOrWhiteSpace(picked) || !choice.Criteria.ContainsKey(picked))
                        {
                            continue;
                        }
                        var conf = Math.Clamp(TryGetDouble(elem, "confidence") ?? 0.75, 0.0, 1.0);
                        result[key] = new SystemOneAnswer.Choice(
                            picked,
                            new Dictionary<string, double>(StringComparer.Ordinal) { [picked] = conf },
                            conf);
                        break;
                    }
                case SystemOneQuestion.Score:
                    {
                        var val = elem.ValueKind == JsonValueKind.Number
                            ? elem.GetDouble()
                            : TryGetDouble(elem, "score") ?? TryGetDouble(elem, "value");
                        if (val is null)
                        {
                            continue;
                        }
                        var conf = Math.Clamp(TryGetDouble(elem, "confidence") ?? 0.75, 0.0, 1.0);
                        result[key] = new SystemOneAnswer.Score(val.Value, [], conf);
                        break;
                    }
                case SystemOneQuestion.Noul:
                    {
                        var val = elem.ValueKind == JsonValueKind.Number
                            ? elem.GetDouble()
                            : elem.ValueKind == JsonValueKind.True ? 1.0
                            : elem.ValueKind == JsonValueKind.False ? 0.0
                            : TryGetDouble(elem, "noul") ?? TryGetDouble(elem, "value");
                        if (val is null)
                        {
                            continue;
                        }
                        result[key] = new SystemOneAnswer.Noul(Math.Clamp(val.Value, 0.0, 1.0));
                        break;
                    }
            }
        }

        return result;
    }

    private static string? TryGetString(JsonElement elem, string prop)
        => elem.ValueKind == JsonValueKind.Object && elem.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString()
            : null;

    private static double? TryGetDouble(JsonElement elem, string prop)
    {
        if (elem.ValueKind != JsonValueKind.Object || !elem.TryGetProperty(prop, out var v))
        {
            return null;
        }
        if (v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d))
        {
            return d;
        }
        if (v.ValueKind == JsonValueKind.String && double.TryParse(v.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
        {
            return parsed;
        }
        return null;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "malformed System One escalation output")]
    private static partial void Warn_malformed_System_One_escalation_outp(ILogger logger, Exception exception);
}

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(Dictionary<string, JsonElement>))]
internal sealed partial class SystemOneJson : JsonSerializerContext;
