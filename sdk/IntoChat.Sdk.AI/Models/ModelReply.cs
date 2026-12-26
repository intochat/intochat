using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Audio;
using IntoChat.Sdk.AI.Knowledge;
using System.Text;
using System.Text.Json;
using System.Text.Json.Schema;
using System.Text.Json.Serialization.Metadata;
using IntoChat.Sdk.AI.Inference;

namespace IntoChat.Sdk.AI.Models;

public static class ModelReply
{
    public const int Corrections = 1;

    public static T Parse<T>(string reply, JsonTypeInfo<T> type)
    {
        ArgumentNullException.ThrowIfNull(type);
        var element = Object(reply);
        try { return element.Deserialize(type) ?? throw new InvalidDataException("The reply's JSON object is empty."); }
        catch (JsonException error) { throw new InvalidDataException($"The reply's JSON object does not fit: {error.Message}", error); }
    }

    public static JsonElement Object(string reply)
    {
        ArgumentNullException.ThrowIfNull(reply);
        var start = reply.IndexOf('{', StringComparison.Ordinal);
        if (start < 0) { throw new InvalidDataException("The reply contains no JSON object."); }
        try
        {
            var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(reply[start..]));
            using var document = JsonDocument.ParseValue(ref reader);
            return document.RootElement.Clone();
        }
        catch (JsonException error) { throw new InvalidDataException($"The reply's JSON object is incomplete or malformed: {error.Message}", error); }
    }

    public static string Correction(string problem) => $"Your previous reply could not be used: {problem} Reply with the JSON object only.";

    public static string Schema<T>(JsonTypeInfo<T> type) => JsonSchemaExporter.GetJsonSchemaAsNode(type).ToJsonString();

    public static string Text(InferenceResult result)
        => string.Concat(result.Messages.SelectMany(static message => message.Content).OfType<AiText>().Select(static text => text.Text)).Trim();

    public static async Task<string> Answer(Func<InferenceRequest, CancellationToken, Task<InferenceResult>> generate, string? instructions, string question,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(generate);
        ArgumentException.ThrowIfNullOrWhiteSpace(question);
        AiMessage[] messages = string.IsNullOrWhiteSpace(instructions)
            ? [new("user", [new AiText(question)])]
            : [new("system", [new AiText(instructions)]), new("user", [new AiText(question)])];
        var result = await generate(new InferenceRequest(messages), ct).ConfigureAwait(false);
        return string.Join('\n', result.Messages.SelectMany(static message => message.Content).OfType<AiText>().Select(static text => text.Text)).Trim();
    }

    public static async Task<T> Ask<T>(IModelInference inference, IReadOnlyList<AiMessage> messages, ModelSelection? model, JsonTypeInfo<T> type,
        int maxCorrections, CancellationToken ct, string? brainId = null, Func<T, string?>? check = null, Func<string, T?>? prose = null,
        InferenceOptions? options = null, Action<InferenceResult>? observe = null)
    {
        ArgumentNullException.ThrowIfNull(inference);
        var descriptor = await inference.Describe(model, null, ct, brainId).ConfigureAwait(false);
        return await Ask((request, token) => inference.Generate(request with { Model = model }, null, token, brainId), descriptor,
            messages, type, maxCorrections, ct, check, prose, options, observe).ConfigureAwait(false);
    }

    public static async Task<T> Ask<T>(Func<InferenceRequest, CancellationToken, Task<InferenceResult>> generate, ModelDescriptor? descriptor,
        IReadOnlyList<AiMessage> messages, JsonTypeInfo<T> type, int maxCorrections, CancellationToken ct, Func<T, string?>? check = null,
        Func<string, T?>? prose = null, InferenceOptions? options = null, Action<InferenceResult>? observe = null)
    {
        ArgumentNullException.ThrowIfNull(generate);
        ArgumentNullException.ThrowIfNull(messages);
        ArgumentNullException.ThrowIfNull(type);
        ArgumentOutOfRangeException.ThrowIfNegative(maxCorrections);
        var (history, resolvedOptions) = PrepareAsk(messages, descriptor, type, options);

        for (var attempt = 0; ; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            var result = await generate(new InferenceRequest([.. history], Options: resolvedOptions), ct).ConfigureAwait(false);
            observe?.Invoke(result);
            var reply = Text(result);
            if (TryReadReply(reply, type, check, prose, out var value, out var problem)) { return value; }
            if (attempt >= maxCorrections) { throw new InvalidDataException(problem); }
            history.Add(new AiMessage("assistant", [new AiText(reply)]));
            history.Add(new AiMessage("user", [new AiText(Correction(problem!))]));
        }
    }

    private static (List<AiMessage> History, InferenceOptions? Options) PrepareAsk<T>(
        IReadOnlyList<AiMessage> messages, ModelDescriptor? descriptor, JsonTypeInfo<T> type, InferenceOptions? options)
    {
        var schema = Schema(type);
        var history = new List<AiMessage>(messages);
        if (descriptor?.StructuredOutput == CapabilitySupport.Supported)
        {
            return (history, (options ?? new()) with { ResponseSchemaJson = schema });
        }

        var leading = history.TakeWhile(static message => message.Role == "system").Count();
        history.Insert(leading, new AiMessage("system", [new AiText($"Reply with one JSON object that matches this JSON schema:\n{schema}")]));
        return (history, options);
    }

    private static bool TryReadReply<T>(string reply, JsonTypeInfo<T> type, Func<T, string?>? check, Func<string, T?>? prose, out T value, out string? problem)
    {
        try
        {
            value = Parse(reply, type);
            if (check?.Invoke(value) is not { } wrong) { problem = null; return true; }
            problem = wrong;
        }
        catch (InvalidDataException error)
        {
            if (prose is not null && prose(reply) is { } read) { value = read; problem = null; return true; }
            problem = error.Message;
        }
        value = default!;
        return false;
    }
}
