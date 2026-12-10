using System.Net;
using System.Text;
using IntoChat.OS.Modules.Infrastructure.Secrets;
using IntoChat.OS.Modules.Infrastructure.Secrets.Contracts;
using Xunit;

namespace IntoChat.OS.Tests.Unit.Modules.Infrastructure.Secrets;

public sealed class OnePasswordCredentialVaultFacts
{
    [Fact]
    public void VaultSecretRef_parses_standard_and_sectioned_op_uris()
    {
        var simple = new VaultSecretRef("op://IntoChat/Anthropic/api-key");
        Assert.Equal("op", simple.Scheme);
        Assert.True(simple.TryParseOnePassword(out var vault, out var item, out var field));
        Assert.Equal("IntoChat", vault);
        Assert.Equal("Anthropic", item);
        Assert.Equal("api-key", field);

        var sectioned = new VaultSecretRef("op://IntoChat/Anthropic/Credentials/api-key");
        Assert.True(sectioned.TryParseOnePassword(out var v2, out var i2, out var f2));
        Assert.Equal("IntoChat", v2);
        Assert.Equal("Anthropic", i2);
        Assert.Equal("api-key", f2);

        var local = new VaultSecretRef("local://anthropic");
        Assert.Equal("local", local.Scheme);
        Assert.False(local.TryParseOnePassword(out _, out _, out _));
    }

    [Fact]
    public async Task ResolveAsync_fetches_field_value_from_connect_api()
    {
        var handler = new StubHttpHandler(req =>
        {
            Assert.Equal("Bearer test-jwt", req.Headers.Authorization?.ToString());
            return req.RequestUri!.AbsolutePath switch
            {
                "/v1/vaults" => JsonResponse("""[{"id":"v1","name":"IntoChat"}]"""),
                "/v1/vaults/v1/items" => JsonResponse("""[{"id":"i1","title":"Anthropic","category":"API_CREDENTIAL"}]"""),
                "/v1/vaults/v1/items/i1" => JsonResponse("""{"id":"i1","title":"Anthropic","fields":[{"id":"f1","label":"api-key","value":"sk-ant-secret"}]}"""),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound)
            };
        });

        using var http = new HttpClient(handler);
        var vault = new OnePasswordCredentialVault(http, new OnePasswordConnectOptions
        {
            Host = new Uri("http://localhost:8080"),
            Token = "test-jwt"
        });

        var resolved = await vault.ResolveAsync(new VaultSecretRef("op://IntoChat/Anthropic/api-key"), TestContext.Current.CancellationToken);
        Assert.Equal("sk-ant-secret", resolved);

        var items = await vault.ListItemsAsync("IntoChat", TestContext.Current.CancellationToken);
        var single = Assert.Single(items);
        Assert.Equal("Anthropic", single.Title);
        Assert.Equal("IntoChat", single.VaultName);
    }

    [Fact]
    public async Task SecretAuthDelegatingHandler_injects_bearer_header_from_vault()
    {
        var inner = new StubHttpHandler(req =>
        {
            Assert.Equal("Bearer resolved-token", req.Headers.Authorization?.ToString());
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        var fakeVault = new StubVault("resolved-token");
        using var authHandler = new SecretAuthDelegatingHandler(fakeVault, new VaultSecretRef("op://IntoChat/GitHub/pat"))
        {
            InnerHandler = inner
        };
        using var client = new HttpClient(authHandler);

        using var response = await client.GetAsync("https://api.github.com/user", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static HttpResponseMessage JsonResponse(string json) =>
        new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private sealed class StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }

    private sealed class StubVault(string? value) : ICredentialVault
    {
        public CredentialVaultProvider Provider => CredentialVaultProvider.OnePasswordConnect;

        public ValueTask<string?> ResolveAsync(VaultSecretRef reference, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(value);

        public ValueTask<IReadOnlyList<VaultItemSummary>> ListItemsAsync(string? vaultName = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<VaultItemSummary>>([]);
    }
}
