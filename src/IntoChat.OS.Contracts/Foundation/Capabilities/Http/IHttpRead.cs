using System.Text.Json;
using DigitalBrain.Contracts;

namespace DigitalBrain.Capabilities.Http;

[Capability("http", 1), NeuronAlias("http")]
public interface IHttpRead
{
    Task<JsonElement> GetJson(string url, CancellationToken ct);

    Task<string> GetText(string url, CancellationToken ct);
}
