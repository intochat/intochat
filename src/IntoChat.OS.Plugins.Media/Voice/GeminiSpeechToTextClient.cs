using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using IntoChat.OS.Modules.AI.Media;
using Microsoft.Extensions.AI;

namespace IntoChat.OS.Modules.AI.Voice;

internal sealed class GeminiSpeechToTextClient : ISpeechToTextClient
{
    private const string TranscribePrompt =
        "Transcribe the spoken audio accurately. Return only the transcription text without commentary.";

    private readonly string _modelId;
    private readonly string _apiKey;
    private readonly IHttpClientFactory? _httpClientFactory;
    private readonly HttpClient? _httpClient;
    private readonly Uri _baseUri;
    private readonly SpeechToTextClientMetadata _metadata;

    public GeminiSpeechToTextClient(
        string modelId,
        string apiKey,
        IHttpClientFactory httpClientFactory,
        Uri? baseUri = null)
        : this(modelId, apiKey, httpClientFactory, httpClient: null, baseUri)
    {
        ArgumentNullException.ThrowIfNull(httpClientFactory);
    }

    internal GeminiSpeechToTextClient(
        string modelId,
        string apiKey,
        HttpClient httpClient,
        Uri? baseUri = null)
        : this(modelId, apiKey, httpClientFactory: null, httpClient, baseUri)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
    }

    private GeminiSpeechToTextClient(
        string modelId,
        string apiKey,
        IHttpClientFactory? httpClientFactory,
        HttpClient? httpClient,
        Uri? baseUri)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelId);
        ArgumentException.ThrowIfNullOrWhiteSpace(apiKey);
        _modelId = modelId.Trim();
        _apiKey = apiKey.Trim();
        _httpClientFactory = httpClientFactory;
        _httpClient = httpClient;
        _baseUri = baseUri ?? GeminiTextToSpeechClient.DefaultBaseUri;
        _metadata = new SpeechToTextClientMetadata("google", _baseUri, _modelId);
    }

    public async Task<SpeechToTextResponse> GetTextAsync(
        Stream audioSpeechStream,
        SpeechToTextOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(audioSpeechStream);

        var audioBytes = await ReadBoundedAudioAsync(audioSpeechStream, MediaNeuron.MaxPayloadBytes, cancellationToken).ConfigureAwait(false);
        var model = string.IsNullOrWhiteSpace(options?.ModelId) ? _modelId : options.ModelId.Trim();
        var endpoint = new Uri(_baseUri, $"/v1beta/models/{Uri.EscapeDataString(model)}:generateContent");
        var payload = BuildRequestJson(DetectAudioMimeType(audioBytes), Convert.ToBase64String(audioBytes));

        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json"),
        };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.TryAddWithoutValidation("x-goog-api-key", _apiKey);

        var client = _httpClient ?? _httpClientFactory!.CreateClient(MediaModuleHook.GeminiHttpClientName);
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"Google Gemini STT request failed with HTTP {(int)response.StatusCode}.");
        }

        return new SpeechToTextResponse(ExtractTranscript(body)) { ModelId = model };
    }

    public async IAsyncEnumerable<SpeechToTextResponseUpdate> GetStreamingTextAsync(
        Stream audioSpeechStream,
        SpeechToTextOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var response = await GetTextAsync(audioSpeechStream, options, cancellationToken).ConfigureAwait(false);
        yield return new SpeechToTextResponseUpdate(response.Text) { Kind = SpeechToTextResponseUpdateKind.TextUpdated, ModelId = response.ModelId };
        yield return new SpeechToTextResponseUpdate { Kind = SpeechToTextResponseUpdateKind.SessionClose, ModelId = response.ModelId };
    }

    public object? GetService(Type serviceType, object? serviceKey = null)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        if (serviceKey is not null) { return null; }
        if (serviceType == typeof(SpeechToTextClientMetadata)) { return _metadata; }
        return serviceType.IsInstanceOfType(this) ? this : null;
    }

    public void Dispose() { }

    internal static string BuildRequestJson(string mimeType, string base64Audio)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WritePropertyName("contents");
            writer.WriteStartArray();
            writer.WriteStartObject();
            writer.WritePropertyName("parts");
            writer.WriteStartArray();
            writer.WriteStartObject();
            writer.WriteString("text", TranscribePrompt);
            writer.WriteEndObject();
            writer.WriteStartObject();
            writer.WritePropertyName("inlineData");
            writer.WriteStartObject();
            writer.WriteString("mimeType", mimeType);
            writer.WriteString("data", base64Audio);
            writer.WriteEndObject();
            writer.WriteEndObject();
            writer.WriteEndArray();
            writer.WriteEndObject();
            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    internal static string ExtractTranscript(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("candidates", out var candidates) || candidates.ValueKind != JsonValueKind.Array)
        {
            return string.Empty;
        }

        var sb = new StringBuilder();
        foreach (var candidate in candidates.EnumerateArray())
        {
            AppendCandidateText(candidate, sb);
            if (sb.Length > 0) { break; }
        }

        return sb.ToString().Trim();
    }

    private static void AppendCandidateText(JsonElement candidate, StringBuilder sb)
    {
        if (!candidate.TryGetProperty("content", out var content)
            || !content.TryGetProperty("parts", out var parts)
            || parts.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        foreach (var part in parts.EnumerateArray())
        {
            if (part.TryGetProperty("text", out var textElement) && textElement.ValueKind == JsonValueKind.String
                && textElement.GetString() is { Length: > 0 } text)
            {
                sb.Append(text);
            }
        }
    }

    internal static string DetectAudioMimeType(ReadOnlySpan<byte> audio)
    {
        if (audio.Length >= 4)
        {
            if (audio[..4].SequenceEqual("RIFF"u8)) { return "audio/wav"; }
            if (audio[..4].SequenceEqual("OggS"u8)) { return "audio/ogg"; }
            if (audio[..4].SequenceEqual("fLaC"u8)) { return "audio/flac"; }
            if (audio[..3].SequenceEqual("ID3"u8) || (audio[0] == 0xFF && (audio[1] & 0xE0) == 0xE0)) { return "audio/mpeg"; }
        }

        return "audio/wav";
    }

    private static async Task<byte[]> ReadBoundedAudioAsync(Stream stream, int maxBytes, CancellationToken ct)
    {
        using var ms = new MemoryStream();
        var buffer = new byte[16 * 1024];
        var total = 0;
        while (true)
        {
            var read = await stream.ReadAsync(buffer, ct).ConfigureAwait(false);
            if (read == 0) { break; }
            total += read;
            if (total > maxBytes) { throw new ArgumentException("Audio payload exceeds the 8 MiB limit."); }
            ms.Write(buffer, 0, read);
        }

        if (total == 0) { throw new ArgumentException("Audio payload cannot be empty."); }
        return ms.ToArray();
    }
}
