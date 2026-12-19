using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DigitalBrain.Runtime.Http.Webhooks;

public sealed record SignedWebhookVector(string Connector, string Secret, string Body, string Header);

public sealed record WebhookVectorKey(string Kty, string Crv, string X, string Y)
{
    public ECDsa ToECDsa() => ECDsa.Create(new ECParameters
    {
        Curve = ECCurve.NamedCurves.nistP256,
        Q = new ECPoint { X = Base64Url.DecodeFromChars(X), Y = Base64Url.DecodeFromChars(Y) },
    });
}

public sealed record ForwardedWebhookVector(
    string HookUrl,
    string Audience,
    string Issuer,
    WebhookVectorKey IssuerKey,
    string Brain,
    DateTimeOffset Clock,
    string Body,
    IReadOnlyDictionary<string, string> Headers,
    string AssertionId);

public sealed record WebhookGoldenVectors(SignedWebhookVector[] Schemes, ForwardedWebhookVector Forwarded)
{
    private const string ResourceName = "DigitalBrain.Runtime.Http.Webhooks.WebhookGoldenVectors.json";

    public static string Json()
    {
        using var stream = typeof(WebhookGoldenVectors).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"The webhook golden vectors resource '{ResourceName}' is missing.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    public static WebhookGoldenVectors Load()
        => JsonSerializer.Deserialize(Json(), WebhookVectorsJson.Default.WebhookGoldenVectors)
            ?? throw new InvalidOperationException("The webhook golden vectors are empty.");
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(WebhookGoldenVectors))]
internal sealed partial class WebhookVectorsJson : JsonSerializerContext;
