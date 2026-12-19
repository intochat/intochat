using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.Extensions.AI;

namespace IntoChat.OS.Modules.AI.Voice;

internal static class GeminiLiveWireProtocol
{
    public static void ParseServerFrame(
        ReadOnlyMemory<byte> utf8Json,
        ConcurrentDictionary<string, string> callNames,
        ref long turnCounter,
        ChannelWriter<RealtimeServerMessage> writer)
    {
        using var doc = JsonDocument.Parse(utf8Json);
        var root = doc.RootElement;
        if (root.TryGetProperty("serverContent", out var serverContent) && serverContent.ValueKind == JsonValueKind.Object)
        {
            EmitServerContent(serverContent, ref turnCounter, writer);
        }

        if (root.TryGetProperty("toolCall", out var toolCall)
            && toolCall.TryGetProperty("functionCalls", out var functionCalls)
            && functionCalls.ValueKind == JsonValueKind.Array)
        {
            EmitToolCalls(functionCalls, callNames, ref turnCounter, writer);
        }
    }

    private static void EmitServerContent(JsonElement serverContent, ref long turnCounter, ChannelWriter<RealtimeServerMessage> writer)
    {
        if (serverContent.TryGetProperty("interrupted", out var interrupted) && interrupted.ValueKind == JsonValueKind.True)
        {
            writer.TryWrite(new RealtimeServerMessage { Type = VoiceRealtimeMessageTypes.Interrupted });
        }

        EmitTranscriptions(serverContent, writer);
        if (serverContent.TryGetProperty("modelTurn", out var modelTurn)
            && modelTurn.TryGetProperty("parts", out var parts)
            && parts.ValueKind == JsonValueKind.Array)
        {
            EmitModelTurnParts(parts, writer);
        }

        if (serverContent.TryGetProperty("turnComplete", out var turnComplete) && turnComplete.ValueKind == JsonValueKind.True)
        {
            var turnId = Interlocked.Increment(ref turnCounter);
            writer.TryWrite(new ResponseCreatedRealtimeServerMessage(RealtimeServerMessageType.ResponseDone)
            {
                ResponseId = $"gemini-{turnId}",
                Status = RealtimeResponseStatus.Completed,
            });
        }
    }

    private static void EmitTranscriptions(JsonElement serverContent, ChannelWriter<RealtimeServerMessage> writer)
    {
        if (serverContent.TryGetProperty("inputTranscription", out var inputTrans)
            && inputTrans.TryGetProperty("text", out var inputText) && inputText.ValueKind == JsonValueKind.String
            && !string.IsNullOrWhiteSpace(inputText.GetString()))
        {
            writer.TryWrite(new InputAudioTranscriptionRealtimeServerMessage(RealtimeServerMessageType.InputAudioTranscriptionCompleted)
            {
                Transcription = inputText.GetString()!.Trim(),
            });
        }

        if (serverContent.TryGetProperty("outputTranscription", out var outputTrans)
            && outputTrans.TryGetProperty("text", out var outputText) && outputText.ValueKind == JsonValueKind.String
            && !string.IsNullOrEmpty(outputText.GetString()))
        {
            writer.TryWrite(new OutputTextAudioRealtimeServerMessage(RealtimeServerMessageType.OutputAudioTranscriptionDelta)
            {
                Text = outputText.GetString()!,
            });
        }
    }

    private static void EmitModelTurnParts(JsonElement parts, ChannelWriter<RealtimeServerMessage> writer)
    {
        foreach (var part in parts.EnumerateArray())
        {
            if ((part.TryGetProperty("inlineData", out var inlineData) || part.TryGetProperty("inline_data", out inlineData))
                && inlineData.TryGetProperty("data", out var dataProp) && dataProp.ValueKind == JsonValueKind.String
                && !string.IsNullOrWhiteSpace(dataProp.GetString()))
            {
                writer.TryWrite(new OutputTextAudioRealtimeServerMessage(RealtimeServerMessageType.OutputAudioDelta) { Audio = dataProp.GetString()! });
            }

            if (part.TryGetProperty("text", out var partText) && partText.ValueKind == JsonValueKind.String
                && !string.IsNullOrEmpty(partText.GetString()))
            {
                writer.TryWrite(new OutputTextAudioRealtimeServerMessage(RealtimeServerMessageType.OutputTextDelta) { Text = partText.GetString()! });
            }
        }
    }

    private static void EmitToolCalls(
        JsonElement functionCalls, ConcurrentDictionary<string, string> callNames, ref long turnCounter, ChannelWriter<RealtimeServerMessage> writer)
    {
        var calls = new List<AIContent>();
        foreach (var call in functionCalls.EnumerateArray())
        {
            var name = call.TryGetProperty("name", out var np) && np.ValueKind == JsonValueKind.String ? np.GetString() : null;
            if (string.IsNullOrWhiteSpace(name)) { continue; }
            var callId = call.TryGetProperty("id", out var ip) && ip.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(ip.GetString())
                ? ip.GetString()! : Guid.NewGuid().ToString("N");
            callNames[callId] = name;

            Dictionary<string, object?>? args = null;
            if (call.TryGetProperty("args", out var argsProp) && argsProp.ValueKind == JsonValueKind.Object)
            {
                args = new Dictionary<string, object?>(StringComparer.Ordinal);
                foreach (var prop in argsProp.EnumerateObject()) { args[prop.Name] = prop.Value.Clone(); }
            }

            calls.Add(new FunctionCallContent(callId, name, args));
        }

        if (calls.Count == 0) { return; }
        var responseId = $"gemini-tool-{Interlocked.Increment(ref turnCounter)}";
        writer.TryWrite(new ResponseOutputItemRealtimeServerMessage(RealtimeServerMessageType.ResponseOutputItemDone)
        {
            ResponseId = responseId,
            Item = new RealtimeConversationItem(calls),
        });
        writer.TryWrite(new ResponseCreatedRealtimeServerMessage(RealtimeServerMessageType.ResponseDone)
        {
            ResponseId = responseId,
            Status = RealtimeResponseStatus.Completed,
        });
    }

    public static string BuildSetupJson(string modelId, RealtimeSessionOptions? options)
    {
        var fullModel = modelId.StartsWith("models/", StringComparison.OrdinalIgnoreCase) ? modelId : $"models/{modelId}";
        var voice = GeminiTextToSpeechClient.ResolveGeminiVoice(options?.Voice);
        return WriteJson(writer =>
        {
            writer.WriteStartObject();
            writer.WritePropertyName("setup");
            writer.WriteStartObject();
            writer.WriteString("model", fullModel);
            WriteSetupConfig(writer, voice, options);
            writer.WriteEndObject();
            writer.WriteEndObject();
        });
    }

    private static void WriteSetupConfig(Utf8JsonWriter writer, string voice, RealtimeSessionOptions? options)
    {
        writer.WritePropertyName("generationConfig");
        writer.WriteStartObject();
        writer.WritePropertyName("responseModalities"); writer.WriteStartArray(); writer.WriteStringValue("AUDIO"); writer.WriteEndArray();
        writer.WritePropertyName("speechConfig"); writer.WriteStartObject();
        writer.WritePropertyName("voiceConfig"); writer.WriteStartObject();
        writer.WritePropertyName("prebuiltVoiceConfig"); writer.WriteStartObject();
        writer.WriteString("voiceName", voice);
        writer.WriteEndObject(); writer.WriteEndObject(); writer.WriteEndObject(); writer.WriteEndObject();
        writer.WritePropertyName("inputAudioTranscription"); writer.WriteStartObject(); writer.WriteEndObject();
        writer.WritePropertyName("outputAudioTranscription"); writer.WriteStartObject(); writer.WriteEndObject();

        if (!string.IsNullOrWhiteSpace(options?.Instructions))
        {
            writer.WritePropertyName("systemInstruction"); writer.WriteStartObject();
            writer.WritePropertyName("parts"); writer.WriteStartArray(); writer.WriteStartObject();
            writer.WriteString("text", options.Instructions);
            writer.WriteEndObject(); writer.WriteEndArray(); writer.WriteEndObject();
        }

        if (options?.Tools is { Count: > 0 } tools) { WriteTools(writer, tools); }
    }

    private static void WriteTools(Utf8JsonWriter writer, IList<AITool> tools)
    {
        var declarations = tools.OfType<AIFunctionDeclaration>().ToArray();
        if (declarations.Length == 0) { return; }
        writer.WritePropertyName("tools"); writer.WriteStartArray(); writer.WriteStartObject();
        writer.WritePropertyName("functionDeclarations"); writer.WriteStartArray();
        foreach (var fn in declarations)
        {
            writer.WriteStartObject();
            writer.WriteString("name", fn.Name);
            if (!string.IsNullOrWhiteSpace(fn.Description)) { writer.WriteString("description", fn.Description); }
            if (fn.JsonSchema.ValueKind == JsonValueKind.Object) { writer.WritePropertyName("parameters"); fn.JsonSchema.WriteTo(writer); }
            writer.WriteEndObject();
        }
        writer.WriteEndArray(); writer.WriteEndObject(); writer.WriteEndArray();
    }

    public static string BuildRealtimeAudioJson(string base64Pcm, int sampleRate)
        => WriteJson(w =>
        {
            w.WriteStartObject(); w.WritePropertyName("realtimeInput"); w.WriteStartObject();
            w.WritePropertyName("audio"); w.WriteStartObject();
            w.WriteString("mimeType", $"audio/pcm;rate={sampleRate}"); w.WriteString("data", base64Pcm);
            w.WriteEndObject(); w.WriteEndObject(); w.WriteEndObject();
        });

    public static string BuildRealtimeMediaJson(string base64Data, string mimeType)
        => WriteJson(w =>
        {
            w.WriteStartObject(); w.WritePropertyName("realtimeInput"); w.WriteStartObject();
            w.WritePropertyName("mediaChunks"); w.WriteStartArray(); w.WriteStartObject();
            w.WriteString("mimeType", mimeType); w.WriteString("data", base64Data);
            w.WriteEndObject(); w.WriteEndArray(); w.WriteEndObject(); w.WriteEndObject();
        });

    public static string BuildToolResponseJson(IReadOnlyList<FunctionResultContent> results, ConcurrentDictionary<string, string> callNames)
        => WriteJson(w =>
        {
            w.WriteStartObject(); w.WritePropertyName("toolResponse"); w.WriteStartObject();
            w.WritePropertyName("functionResponses"); w.WriteStartArray();
            foreach (var r in results)
            {
                var callId = r.CallId ?? string.Empty;
                var name = callNames.TryRemove(callId, out var resolved) ? resolved : TalkEndpoint.BrainTurnToolName;
                w.WriteStartObject(); w.WriteString("id", callId); w.WriteString("name", name);
                w.WritePropertyName("response"); w.WriteStartObject(); w.WriteString("result", r.Result?.ToString() ?? string.Empty);
                w.WriteEndObject(); w.WriteEndObject();
            }
            w.WriteEndArray(); w.WriteEndObject(); w.WriteEndObject();
        });

    public static string BuildClientTextTurnJson(string text)
        => WriteJson(w =>
        {
            w.WriteStartObject(); w.WritePropertyName("clientContent"); w.WriteStartObject();
            w.WritePropertyName("turns"); w.WriteStartArray(); w.WriteStartObject();
            w.WriteString("role", "user"); w.WritePropertyName("parts"); w.WriteStartArray();
            w.WriteStartObject(); w.WriteString("text", text); w.WriteEndObject();
            w.WriteEndArray(); w.WriteEndObject(); w.WriteEndArray();
            w.WriteBoolean("turnComplete", true); w.WriteEndObject(); w.WriteEndObject();
        });

    public static string BuildInterruptJson() => """{"clientContent":{"turns":[],"turnComplete":true}}""";

    private static string WriteJson(Action<Utf8JsonWriter> write)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream)) { write(writer); }
        return Encoding.UTF8.GetString(stream.ToArray());
    }
}
