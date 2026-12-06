using System.Net;
using System.Text;
using IntoChat.OS.Modules.Infrastructure.Secrets;
using IntoChat.OS.Modules.Infrastructure.Secrets.Contracts;
using Xunit;

namespace IntoChat.OS.Tests.Unit.Modules.Infrastructure.Secrets;

public sealed class VaultwardenCredentialVaultFacts
{
    [Fact]
    public void VaultSecretRef_parses_bitwarden_uris()
    {
        var pat = new VaultSecretRef("bw://Muncly CRM/pat");
        Assert.Equal("bw", pat.Scheme);
        Assert.True(pat.TryParseBitwarden(out var item, out var field));
        Assert.Equal("Muncly CRM", item);
        Assert.Equal("pat", field);

        var op = new VaultSecretRef("op://IntoChat/Muncly CRM/pat");
        Assert.False(op.TryParseBitwarden(out _, out _));
    }

    [Fact]
    public async Task ResolveAsync_fetches_login_and_custom_fields_from_vaultwarden()
    {
        var handler = new StubHttpHandler(req =>
        {
            Assert.Equal("Bearer bw-token", req.Headers.Authorization?.ToString());
            return req.RequestUri!.AbsolutePath switch
            {
                "/api/ciphers" => JsonResponse("""
                {
                  "data": [
                    {
                      "id": "c1",
                      "name": "Muncly CRM",
                      "type": 1,
                      "notes": "CRM credentials",
                      "login": { "username": "alice@muncly.com", "password": "pw-secret" },
                      "fields": [ { "name": "pat", "value": "mnc_live_123" } ]
                    }
                  ]
                }
                """),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound)
            };
        });

        using var http = new HttpClient(handler);
        var vault = new VaultwardenCredentialVault(http, new VaultwardenOptions
        {
            Host = new Uri("http://localhost:8085"),
            ApiToken = "bw-token"
        });

        var ct = TestContext.Current.CancellationToken;
        Assert.Equal("alice@muncly.com", await vault.ResolveAsync(new VaultSecretRef("bw://Muncly CRM/username"), ct));
        Assert.Equal("pw-secret", await vault.ResolveAsync(new VaultSecretRef("bw://Muncly CRM/password"), ct));
        Assert.Equal("mnc_live_123", await vault.ResolveAsync(new VaultSecretRef("bw://Muncly CRM/pat"), ct));

        var items = await vault.ListItemsAsync(cancellationToken: ct);
        var single = Assert.Single(items);
        Assert.Equal("Muncly CRM", single.Title);
        Assert.Equal("LOGIN", single.Category);
    }

    private static HttpResponseMessage JsonResponse(string json) =>
        new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private sealed class StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }
}
