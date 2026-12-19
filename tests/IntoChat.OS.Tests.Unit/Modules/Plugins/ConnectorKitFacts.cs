using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.OS.Modules.Plugins.ConnectorKit;

namespace IntoChat.OS.Modules.Plugins.Tests.Unit;

public sealed class ConnectorKitFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("https://api.example.test/v1", false, true)]
    [InlineData("http://127.0.0.1:8080/v1", false, false)]
    [InlineData("http://localhost:8080/v1", false, false)]
    [InlineData("http://api.example.test/v1", false, false)]
    [InlineData("http://127.0.0.1:8080/v1", true, true)]
    [InlineData("http://localhost:8080/v1", true, true)]
    [InlineData("http://api.example.test/v1", true, false)]
    [InlineData("https://api.example.test/v1", true, true)]
    public void IsValidAllowsLoopbackHttpOnlyWhenConfigured(string value, bool allowLoopbackHttp, bool expected)
        => Assert.Equal(expected, HttpsEndpoint.IsValid(new Uri(value), requireHttps: true, allowLoopbackHttp));

    [Theory]
    [InlineData("https://api.example.test/v1", true, true)]
    [InlineData("https://api.example.test/v1", false, true)]
    [InlineData("http://127.0.0.1:8080/v1", true, true)]
    [InlineData("http://localhost:8080/v1", true, true)]
    [InlineData("http://api.example.test/v1", true, false)]
    [InlineData("http://api.example.test/v1", false, true)]
    [InlineData("ftp://api.example.test/v1", false, false)]
    [InlineData("https://user:pass@api.example.test/v1", false, false)]
    [InlineData("https://10.0.0.1/v1", false, false)]
    [InlineData("https://169.254.169.254/latest", false, false)]
    [InlineData("https://[fd00::1]/v1", false, false)]
    [InlineData("not-a-url", false, false)]
    public void HttpsEndpointAppliesTheOneUrlRule(string value, bool requireHttps, bool expected)
        => Assert.Equal(expected, HttpsEndpoint.IsValid(Uri.TryCreate(value, UriKind.Absolute, out var uri) ? uri : null, requireHttps, allowLoopbackHttp: true));

    [Theory]
    [InlineData("https://example.test/base/", true, true, true, true)]
    [InlineData("https://example.test/base/", true, true, false, true)]
    [InlineData("https://example.test/base", true, true, true, false)]
    [InlineData("https://example.test/base/?q=1", true, true, false, false)]
    [InlineData("https://example.test/base/#f", true, true, false, false)]
    [InlineData("http://example.test/base/", true, true, true, false)]
    [InlineData("http://127.0.0.1:8080/base/", true, true, true, true)]
    public void IsCleanBaseChecksSchemeCredentialsQueryFragmentAndDirectory(string value, bool requireHttps, bool allowLoopbackHttp, bool directory, bool expected)
        => Assert.Equal(expected, HttpsEndpoint.IsCleanBase(new Uri(value), requireHttps, allowLoopbackHttp, directory));

    [Theory]
    [InlineData("https://example.test/api", true)]
    [InlineData("http://example.test/api", true)]
    [InlineData("ftp://example.test/api", false)]
    [InlineData(" /api", false)]
    [InlineData(null, false)]
    public void TryParseHttpAcceptsOnlyAbsoluteHttpAndHttps(string? value, bool expected)
        => Assert.Equal(expected, HttpsEndpoint.TryParseHttp(value, out _));

    [Fact]
    public async Task ConnectorHttpSendsAuthorizedJsonAndDecodesTheTypedResponse()
    {
        Capture? seen = null;
        using var handler = new Stub(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"Value":"ok"}""", System.Text.Encoding.UTF8, "application/json"),
        }, request =>
        {
            seen = new Capture(request.Method, request.RequestUri!, request.Headers.Authorization?.ToString(),
                request.Headers.Accept.ToString(), request.Headers.TryGetValues("X-Custom", out var custom) ? custom.FirstOrDefault() : null);
        });
        using var client = new HttpClient(handler);
        using var body = ConnectorHttp.JsonBody(new ConnectorKitRequest("q"), ConnectorKitSampleJson.Default.ConnectorKitRequest);

        var result = await ConnectorHttp.SendJsonAsync(client, ConnectorHttp.Request(
            HttpMethod.Post, new Uri("https://example.test/search"), body, bearer: "tok", headers: headers => headers.Add("X-Custom", "yes")),
            ConnectorKitSampleJson.Default.ConnectorKitResponse, Ct);

        Assert.Equal("ok", result?.Value);
        Assert.Equal(HttpMethod.Post, seen!.Method);
        Assert.Equal("Bearer tok", seen.Authorization);
        Assert.Equal("application/json", seen.Accept);
        Assert.Equal("yes", seen.Custom);
    }

    [Fact]
    public async Task ConnectorHttpKeepsTheStatusAndBodyOnARefusal()
    {
        using var handler = new Stub(new HttpResponseMessage(HttpStatusCode.TooManyRequests)
        {
            Content = new StringContent("""{"error":"slow down"}""", System.Text.Encoding.UTF8, "application/json"),
        });
        using var client = new HttpClient(handler);
        using var request = ConnectorHttp.Request(HttpMethod.Get, new Uri("https://example.test/x"));

        var error = await Assert.ThrowsAsync<ConnectorHttpException>(
            () => ConnectorHttp.SendJsonAsync(client, request, ConnectorKitSampleJson.Default.ConnectorKitResponse, Ct));

        Assert.True(error.StatusIs(HttpStatusCode.TooManyRequests));
        Assert.Contains("slow down", error.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ConnectorHttpLeavesATransportFailureAsHttpRequestException()
    {
        using var handler = new Throwing();
        using var client = new HttpClient(handler);
        using var request = ConnectorHttp.Request(HttpMethod.Get, new Uri("https://example.test/x"));

        var error = await Assert.ThrowsAsync<HttpRequestException>(
            () => ConnectorHttp.SendJsonAsync(client, request, ConnectorKitSampleJson.Default.ConnectorKitResponse, Ct));

        Assert.Equal("down", error.Message);
    }

    private sealed record Capture(HttpMethod Method, Uri Uri, string? Authorization, string Accept, string? Custom);

    private sealed class Stub(HttpResponseMessage response, Action<HttpRequestMessage>? observe = null) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            observe?.Invoke(request);
            return Task.FromResult(response);
        }
    }

    private sealed class Throwing : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => throw new HttpRequestException("down");
    }
}

internal sealed record ConnectorKitRequest(string Query);

internal sealed record ConnectorKitResponse(string Value);

[JsonSerializable(typeof(ConnectorKitRequest))]
[JsonSerializable(typeof(ConnectorKitResponse))]
internal sealed partial class ConnectorKitSampleJson : JsonSerializerContext;
