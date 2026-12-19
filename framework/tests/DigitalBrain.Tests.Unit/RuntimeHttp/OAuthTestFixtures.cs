using System.Net;
using System.Text;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Compute;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Connectors;
using DigitalBrain.Capabilities.Connections.Integrations;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Http.Connections.OAuth;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace DigitalBrain.Tests.Unit.RuntimeHttp;

internal static class OAuthTestKit
{
    public static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static DefaultHttpContext CreateCallbackContext(IServiceProvider provider, string path, string query)
    {
        var context = new DefaultHttpContext { RequestServices = provider };
        context.Request.Method = HttpMethods.Get;
        context.Request.Scheme = "https";
        context.Request.Host = new HostString("acme.test");
        context.Request.Path = path;
        context.Request.QueryString = new QueryString(query);
        context.Response.Body = new MemoryStream();
        return context;
    }

    public static async Task<string> ReadResponseBodyAsync(HttpContext context)
    {
        context.Response.Body.Position = 0;
        return await new StreamReader(context.Response.Body).ReadToEndAsync(Ct);
    }

    public static Dictionary<string, string> ParseQuery(string query)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var idx = pair.IndexOf('=', StringComparison.Ordinal);
            if (idx > 0)
            {
                result[Uri.UnescapeDataString(pair[..idx])] = Uri.UnescapeDataString(pair[(idx + 1)..]);
            }
        }
        return result;
    }

    public static OAuthTokenExchange CreateExchange(
        IReadOnlyList<ConnectorDefinition> connectors,
        IOAuthIntegrationResolver resolver,
        IOptions<OAuthConnectionsOptions> options,
        TimeProvider clock,
        IHttpClientFactory clientFactory,
        EdgeAuthority edge) =>
        new(connectors, resolver, options, clock, clientFactory, new ModulePriceListRegistry([]), edge);
}

internal sealed class FakeOAuthClock(DateTimeOffset start) : TimeProvider
{
    private DateTimeOffset _now = start;
    public override DateTimeOffset GetUtcNow() => _now;
    public void Advance(TimeSpan delta) => _now = _now.Add(delta);
}

internal sealed class TestCallerCarrier : ICallerCarrier
{
    private readonly AsyncLocal<Caller?> _caller = new();
    private readonly AsyncLocal<bool> _kernel = new();

    public Caller? Current => _caller.Value;
    public bool IsKernelActive => _kernel.Value || _caller.Value?.Actor is Actor.Kernel;

    public IDisposable Enter(Caller? caller)
    {
        var prev = _caller.Value;
        _caller.Value = caller;
        return new Scope(() => _caller.Value = prev);
    }

    public IDisposable EnterKernelScope(bool clearCaller)
    {
        var prevKernel = _kernel.Value;
        var prevCaller = _caller.Value;
        _kernel.Value = true;
        if (clearCaller) { _caller.Value = null; }
        return new Scope(() => { _kernel.Value = prevKernel; _caller.Value = prevCaller; });
    }

    private sealed class Scope(Action onDispose) : IDisposable
    {
        public void Dispose() => onDispose();
    }
}

internal sealed class FakeIntegrationResolver(Dictionary<string, FakeIntegrationHandle> handles) : IOAuthIntegrationResolver
{
    public IIntegrationHandle Get(string integrationId) => handles[integrationId];
}

internal sealed class FakeIntegrationHandle(string id, IntegrationStatus status, Dictionary<string, string> values, Dictionary<string, string>? settings = null) : IIntegrationHandle
{
    public static FakeIntegrationHandle Ready(string id, string clientId, string clientSecret) =>
        new(id, IntegrationStatus.Ready, new Dictionary<string, string>(StringComparer.Ordinal) { ["ClientId"] = clientId, ["ClientSecret"] = clientSecret });

    public static FakeIntegrationHandle Partial(string id, string clientId) =>
        new(id, IntegrationStatus.Partial, new Dictionary<string, string>(StringComparer.Ordinal), new Dictionary<string, string>(StringComparer.Ordinal) { ["ClientId"] = clientId });

    public string IntegrationId => id;
    public Task<IntegrationSnapshot> ReadAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(new IntegrationSnapshot { IntegrationId = id, Status = status, MissingFields = [], Settings = settings ?? [], Revision = 1 });
    public Task<string> ReadSecretAsync(string field, CancellationToken cancellationToken = default) => Task.FromResult(values[field]);
    public Task<ReleasedIntegration> ReleaseAsync(CancellationToken cancellationToken = default) => Task.FromResult(new ReleasedIntegration { Values = values });
}

internal sealed class ThrowingHandler : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        => throw new HttpRequestException("Simulated network failure.");
}

internal sealed class ToggleAuthorizationGate : IOAuthDeviceAuthorizationGate
{
    public bool Deny { get; set; }

    public ValueTask AuthorizeAsync(BrainId brainId, string connectorId, CancellationToken ct = default)
    {
        if (Deny)
        {
            throw new UnauthorizedAccessException("Denied by test gate.");
        }
        return ValueTask.CompletedTask;
    }
}

internal sealed class StubHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
{
    public List<string> RequestedNames { get; } = [];
    public HttpClient CreateClient(string name)
    {
        RequestedNames.Add(name);
        return new HttpClient(handler, disposeHandler: false);
    }
}

internal sealed class ScriptedHandler : HttpMessageHandler
{
    private readonly Queue<(HttpStatusCode Status, string Body)> _responses = new();
    public List<Uri> RequestedUris { get; } = [];
    public List<string> Forms { get; } = [];

    public void Enqueue(HttpStatusCode status, string body) => _responses.Enqueue((status, body));

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        RequestedUris.Add(request.RequestUri!);
        if (request.Content is { } content)
        {
            Forms.Add(await content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
        }
        var (status, body) = _responses.Dequeue();
        return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }
}

internal sealed class RecordingConnectionInbound : IConnectionInbound
{
    public OAuthGrant? LastGrant { get; set; }

    public Task<ConnectionView> AcceptGrant(OAuthGrant grant)
    {
        LastGrant = grant;
        return Task.FromResult(new ConnectionView("forge", "main", grant.AuthMethodId, ConnectionStatus.Connected, "ada", grant.ExpiresAt, null, "Connected"));
    }
}

internal sealed class SingleInboundProxies(IConnectionInbound inbound) : INeuronProxies
{
    public T Get<T>(NeuronId id) where T : class => (T)(object)inbound;
}

internal sealed class FakeDirectoryPort(Member? member) : IIdentityDirectoryPort
{
    public Member? MemberToReturn { get; set; } = member;
    public Task<Member?> Membership(string brainScopeId, string principalId, CancellationToken cancellationToken) => Task.FromResult(MemberToReturn);
    public Task<Account?> ReadAccount(string accountId, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<Account?> OwnerOfBrain(string brainId, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task EnsureAccount(Account account, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<BrainProvision> CreateBrain(string accountId, string principalId, string operationId, string displayName, BrainKind kind, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<BrainProvision> EnsureBrain(Member owner, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<BrainProvision> ProvisionOwner(Member owner, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<bool> IsRegistered(string principalId, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<BrainProvision> RegisterPrincipal(string principalId, string displayName, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<BrainProvision?> CompleteRegistration(string principalId, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<IReadOnlyList<BrainEntry>> BrainsOf(string principalId, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<BrainKind> KindOf(string brainScopeId, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<bool> BrainExists(string brainScopeId, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<Member?> EnsureMember(Member member, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task RemoveMember(string brainScopeId, string accountId, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task RemovePrincipalMember(string brainScopeId, string principalId, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<CallDecision?> Authorize(CallRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<IReadOnlyList<Grant>> ListGrants(string brainScopeId, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<Grant?> GrantAsOwner(Grant grant, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<bool> RevokeAsOwner(string appId, string semanticTypeId, GrantMode mode, CancellationToken cancellationToken) => throw new NotSupportedException();
}
