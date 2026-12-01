using System.Text;
using System.Text.Json;
using System.Text.Json.Schema;
using System.Text.Json.Serialization.Metadata;
using IntoChat.OS.Modules.AI.Inference;

namespace IntoChat.OS.Modules.AI.Models;

// A model's reply read as one typed JSON object, and the one way to ask a model for one. Ask sends T's schema as the request's
// response schema when the model declares structured output (InferenceMapping refuses it otherwise) and in the prompt when it
// does not, reads the reply with Parse, and sends one standard correction back for a reply it cannot use.
public static class ModelReply
{
    // The corrections a caller sends unless it has a reason to send more or none.
    public const int Corrections = 1;

    // Models sometimes wrap the JSON in a code fence or add prose around it; read the first complete object.
    // A reply with no object, a truncated object or one that does not fit T throws InvalidDataException.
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

    // The one-shot plain-text ask: instructions (left out when blank) and one question, the reply's text parts joined by a newline (unlike Text, which feeds JSON parsing and joins none).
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

    // For a caller whose model sits behind its own seam: generate is one call to the model descriptor describes (null when the
    // seam cannot say, which sends the schema in the prompt). check names what is wrong with a parsed value, or null when it is
    // usable; prose reads a reply that holds no usable object, or returns default. When the corrections are spent the last
    // problem is thrown as InvalidDataException.
    public static async Task<T> Ask<T>(Func<InferenceRequest, CancellationToken, Task<InferenceResult>> generate, ModelDescriptor? descriptor,
        IReadOnlyList<AiMessage> messages, JsonTypeInfo<T> type, int maxCorrections, CancellationToken ct, Func<T, string?>? check = null,
        Func<string, T?>? prose = null, InferenceOptions? options = null, Action<InferenceResult>? observe = null)
    {
        ArgumentNullException.ThrowIfNull(generate);
        ArgumentNullException.ThrowIfNull(messages);
        ArgumentNullException.ThrowIfNull(type);
        ArgumentOutOfRangeException.ThrowIfNegative(maxCorrections);
        var schema = Schema(type);
        var history = new List<AiMessage>(messages);
        if (descriptor?.StructuredOutput == CapabilitySupport.Supported)
        {
            options = (options ?? new()) with { ResponseSchemaJson = schema };
        }
        else
        {
            var leading = history.TakeWhile(static message => message.Role == "system").Count();
            history.Insert(leading, new AiMessage("system", [new AiText($"Reply with one JSON object that matches this JSON schema:\n{schema}")]));
        }

        for (var attempt = 0; ; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            var result = await generate(new InferenceRequest([.. history], Options: options), ct).ConfigureAwait(false);
            observe?.Invoke(result);
            var reply = Text(result);
            string problem;
            try
            {
                var value = Parse(reply, type);
                if (check?.Invoke(value) is not { } wrong) { return value; }
                problem = wrong;
            }
            catch (InvalidDataException error)
            {
                if (prose is not null && prose(reply) is { } read) { return read; }
                problem = error.Message;
            }

            if (attempt >= maxCorrections) { throw new InvalidDataException(problem); }
            history.Add(new AiMessage("assistant", [new AiText(reply)]));
            history.Add(new AiMessage("user", [new AiText(Correction(problem))]));
        }
    }
}
