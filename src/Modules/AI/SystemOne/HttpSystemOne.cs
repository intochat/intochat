using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain.Capabilities.Connections.Integrations;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.SystemOne;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.AI;

internal sealed class HttpSystemOne(
    IOptions<AIOptions> options,
    IHttpClientFactory clients,
    IModuleIntegrations<AIModule>? integrations = null)
{
    internal const string IntegrationId = "typesafe";
    internal const string HttpClientName = nameof(HttpSystemOne);

    public async Task<bool> IsReadyAsync(CancellationToken cancellationToken)
    {
        if (integrations is null) { return false; }
        var snapshot = await integrations.Get(IntegrationId).ReadAsync(cancellationToken).ConfigureAwait(false);
        return snapshot.Status == IntegrationStatus.Ready;
    }

    public async Task<SystemOneResult> Ask(SystemOneRequest request, CancellationToken cancellationToken)
    {
        if (integrations is null)
        {
            throw new ProviderUnavailableException(IntegrationId, IntegrationStatus.Unconfigured.ToString(), []);
        }

        var handle = integrations.Get(IntegrationId);
        var snapshot = await handle.ReadAsync(cancellationToken).ConfigureAwait(false);
        if (snapshot.Status != IntegrationStatus.Ready)
        {
            throw new ProviderUnavailableException(IntegrationId, snapshot.Status.ToString(), snapshot.MissingFields);
        }

        var released = await handle.ReleaseAsync(cancellationToken).ConfigureAwait(false);
        var endpoint = snapshot.Settings.TryGetValue(AiIntegrations.EndpointField, out var configured) && configured.Length > 0
            ? configured
            : options.Value.SystemOne.Endpoint;
        var model = request.Model is { Length: > 0 } ? request.Model : ResolveFastSystemOneModel(options.Value) ?? options.Value.SystemOne.Model;
        var questions = request.Questions.ToDictionary(static kv => kv.Key, static kv => Body(kv.Value), StringComparer.Ordinal);
        var payload = new RequestDto(request.State, model, questions);

        var target = ProviderEndpointHttp.Require(new Uri($"{endpoint.TrimEnd('/')}/v1/systemone", UriKind.Absolute), options.Value);
        using var http = clients.CreateClient(HttpClientName);
        using var message = new HttpRequestMessage(HttpMethod.Post, target)
        {
            Content = JsonContent.Create(payload, SystemOneJsonContext.Default.RequestDto),
        };
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", released.Values[AiIntegrations.ApiKeyField]);
        using var response = await http.SendAsync(message, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        var parsed = await response.Content.ReadFromJsonAsync(SystemOneJsonContext.Default.Response, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("TypeSafe returned an empty response.");
        var answers = parsed.Answers.ToDictionary(static kv => kv.Key, static kv => Answer(kv.Value), StringComparer.Ordinal);
        return new SystemOneResult(parsed.Model, answers, parsed.Usage?.InputTokens ?? 0, parsed.Usage?.OutputTokens ?? 0);
    }

    private static string? ResolveFastSystemOneModel(AIOptions ai)
    {
        var map = ai.Roles.ToRoleMap();
        if (map.Device.TryGetValue(ModelRole.Fast, out var devId) && KnownModels.Find(devId.Value) is { } devCard && AIOptionsExtensions.IsSystemOne(devCard))
        {
            return devCard.Id.Value;
        }

        if (map.Cloud.TryGetValue(ModelRole.Fast, out var cloudId) && KnownModels.Find(cloudId.Value) is { } cloudCard && AIOptionsExtensions.IsSystemOne(cloudCard))
        {
            return cloudCard.Id.Value;
        }

        return null;
    }

    private static QuestionDto Body(SystemOneQuestion question) => question switch
    {
        SystemOneQuestion.Choice choice => new("choice", choice.Instructions, JsonSerializer.SerializeToElement(choice.Criteria, SystemOneJsonContext.Default.DictionaryStringString)),
        SystemOneQuestion.Score score => new("score", score.Instructions, JsonSerializer.SerializeToElement(score.Criteria, SystemOneJsonContext.Default.StringArray)),
        SystemOneQuestion.Noul noul => new("noul", noul.Instructions, null),
        _ => throw new NotSupportedException($"{question.GetType().Name} is not a TypeSafe question."),
    };

    private static SystemOneAnswer Answer(AnswerDto answer) => answer.Type switch
    {
        "choice" => new SystemOneAnswer.Choice(answer.Choice ?? "", answer.Probabilities ?? [], answer.Confidence ?? 0),
        "score" => new SystemOneAnswer.Score(answer.Score ?? 0, answer.Probabilities ?? [], answer.Confidence ?? 0),
        "noul" => new SystemOneAnswer.Noul(answer.Noul ?? 0),
        _ => throw new InvalidOperationException($"TypeSafe answered an unknown question type '{answer.Type}'."),
    };

    internal sealed record RequestDto(string State, string Model, Dictionary<string, QuestionDto> Questions);

    internal sealed record QuestionDto(
        string Type,
        string Instructions,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] JsonElement? Criteria);

    internal sealed record Response(string Model, Dictionary<string, AnswerDto> Answers, UsageDto? Usage);

    internal sealed record AnswerDto(string Type, string? Choice, double? Score, double? Noul, double? Confidence, Dictionary<string, double>? Probabilities);

    internal sealed record UsageDto(
        [property: JsonPropertyName("input_tokens")] int InputTokens,
        [property: JsonPropertyName("output_tokens")] int OutputTokens);
}
