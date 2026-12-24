using System.ClientModel;
using System.ClientModel.Primitives;
using IntoChat.Capabilities.Http;
using OpenAI;

namespace IntoChat.Modules.AI.Models;

internal sealed record OpenAiEndpointSpec(
    Uri BaseV1Url,
    Func<CancellationToken, ValueTask<string?>> GetBearerTokenAsync,
    string HttpClientName);

internal sealed class OpenAiEndpointClientFactory(IEgress? egress = null)
{
    public async Task<OpenAIClient> CreateAsync(OpenAiEndpointSpec spec, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(spec);
        var token = await spec.GetBearerTokenAsync(ct).ConfigureAwait(false);
        var http = (egress ?? Egress.PublicOnly).Client(spec.HttpClientName);
        http.Timeout = Timeout.InfiniteTimeSpan;
        var options = new OpenAIClientOptions
        {
            Endpoint = spec.BaseV1Url,
            Transport = new HttpClientPipelineTransport(http),
        };
        return new OpenAIClient(
            new ApiKeyCredential(string.IsNullOrWhiteSpace(token) ? "local" : token.Trim()),
            options);
    }
}
