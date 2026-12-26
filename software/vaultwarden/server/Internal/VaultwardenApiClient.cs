using System.Text.Json;
using IntoChat.Capabilities.Secrets;
using IntoChat.Sdk.Secrets;

namespace IntoChat.Vaultwarden.Internal;

internal sealed class VaultwardenApiClient(HttpClient http)
{
    public async Task<ExternalSecretDescriptor[]> ListCiphersAsync(string orgId, CancellationToken ct)
    {
        using var response = await http.GetAsync($"api/sync?org={Uri.EscapeDataString(orgId)}", ct);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        var list = new List<ExternalSecretDescriptor>();
        if (doc.RootElement.TryGetProperty("ciphers", out var ciphers))
        {
            foreach (var item in ciphers.EnumerateArray())
            {
                var id = item.GetProperty("id").GetString() ?? string.Empty;
                var name = item.GetProperty("name").GetString() ?? string.Empty;
                var slotRef = new SecretRef
                {
                    Reference = $"{SecretRef.NamedPrefix}vaultwarden.{orgId}.{id}",
                    Label = name,
                    Status = SecretStatus.Set,
                };
                list.Add(new ExternalSecretDescriptor(id, name, orgId, slotRef));
            }
        }

        return [.. list];
    }
}
