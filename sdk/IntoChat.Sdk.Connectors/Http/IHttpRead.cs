using System.Text.Json;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;

namespace IntoChat.Sdk.Connectors.Http;

[Capability("http", 1), NeuronAlias("http")]
public interface IHttpRead
{
    Task<JsonElement> GetJson(string url, CancellationToken ct);

    Task<string> GetText(string url, CancellationToken ct);
}
