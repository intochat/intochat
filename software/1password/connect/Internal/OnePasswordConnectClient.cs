using System.Text.Json;
using IntoChat.Capabilities.Secrets;
using IntoChat.Sdk.Secrets;

namespace IntoChat.OnePassword.Internal;

internal sealed class OnePasswordConnectClient(HttpClient http)
{
    public async Task<ExternalSecretDescriptor[]> ListVaultItemsAsync(string vaultId, CancellationToken ct)
    {
        using var response = await http.GetAsync($"v1/vaults/{Uri.EscapeDataString(vaultId)}/items", ct);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        var list = new List<ExternalSecretDescriptor>();
        foreach (var item in doc.RootElement.EnumerateArray())
        {
            var id = item.GetProperty("id").GetString() ?? string.Empty;
            var title = item.GetProperty("title").GetString() ?? string.Empty;
            var slotRef = new SecretRef
            {
                Reference = $"{SecretRef.NamedPrefix}1password.{vaultId}.{id}",
                Label = title,
                Status = SecretStatus.Set,
            };
            list.Add(new ExternalSecretDescriptor(id, title, vaultId, slotRef));
        }

        return [.. list];
    }
}
