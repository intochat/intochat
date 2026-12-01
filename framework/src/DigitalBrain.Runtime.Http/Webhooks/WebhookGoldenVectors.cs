using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DigitalBrain.Runtime.Http.Webhooks;

/// <summary>One delivery a service signed with a connection's secret, and the signature header it carries.</summary>
public sealed record SignedWebhookVector(string Connector, string Secret, string Body, string Header);

/// <summary>The public P-256 key of the issuer that signed the forwarded vector, as a JWK.</summary>
public sealed record WebhookVectorKey(string Kty, string Crv, string X, string Y)
{
    /// <summary>The key, for verification only.</summary>
    public ECDsa ToECDsa() => ECDsa.Create(new ECParameters
    {
        Curve = ECCurve.NamedCurves.nistP256,
        Q = new ECPoint { X = Base64Url.DecodeFromChars(X), Y = Base64Url.DecodeFromChars(Y) },
    });
}

/// <summary>
/// One delivery a trusted issuer forwarded to a hook URL: the original body and headers, with <c>Authorization: Service &lt;jwt&gt;</c>
/// signed for the hook URL's origin, operation <see cref="WebhookRoutes.ForwardOperation"/>, this brain as subject and a 30-second life.
/// </summary>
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

/// <summary>
/// The webhook golden vectors, shipped with the package so every side (a brain's gate, a forwarding issuer) proves its signatures and
/// assertion bindings against the same bytes: one signed delivery per scheme and one forwarded delivery. The HMACs were checked with an
/// independent implementation; never regenerate the vectors from <see cref="WebhookSignature"/>.
/// </summary>
public sealed record WebhookGoldenVectors(SignedWebhookVector[] Schemes, ForwardedWebhookVector Forwarded)
{
    private const string ResourceName = "DigitalBrain.Runtime.Http.Webhooks.WebhookGoldenVectors.json";

    /// <summary>The raw JSON of the vectors.</summary>
    public static string Json()
    {
        using var stream = typeof(WebhookGoldenVectors).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"The webhook golden vectors resource '{ResourceName}' is missing.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>The vectors.</summary>
    public static WebhookGoldenVectors Load()
        => JsonSerializer.Deserialize(Json(), WebhookVectorsJson.Default.WebhookGoldenVectors)
            ?? throw new InvalidOperationException("The webhook golden vectors are empty.");
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(WebhookGoldenVectors))]
internal sealed partial class WebhookVectorsJson : JsonSerializerContext;
