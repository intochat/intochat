using System.Text.Json;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Software;
using IntoChat.Sdk.Tools;

namespace IntoChat;

public interface IConnectionHosts
{
    Task<IReadOnlyList<string>?> AllowedHosts(BrainId brain, string connectionKey, CancellationToken ct);

    static string[] Parse(string? text)
    {
        var trimmed = (text ?? "").Trim();
        if (trimmed.StartsWith('['))
        {
            using var json = JsonDocument.Parse(trimmed);
            return [.. json.RootElement.EnumerateArray().Select(entry => (entry.GetString() ?? "").Trim()).Where(host => host.Length > 0)];
        }

        return [.. trimmed.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
    }
}

[NeuronAlias("http.connection"), DefaultNeuronType(TypeName)]
public interface IHttpConnection
{
    const string TypeName = "http";

    [Orleans.Concurrency.ReadOnly]
    Task<string[]> AllowedHosts();
}
