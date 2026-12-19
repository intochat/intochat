using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Runtime.Http.Storage;
using DigitalBrain.Testing;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace DigitalBrain.Runtime.Http.Tests.Integration;

internal sealed class StorageContentHost : IAsyncDisposable
{
    public const string Key = "b1/disk/main";
    private readonly WebApplication _app;

    private StorageContentHost(WebApplication app, HttpClient client, WatchedStorage storage, EndpointClock clock)
    {
        _app = app;
        Client = client;
        Storage = storage;
        Clock = clock;
        Book = app.Services.GetRequiredService<UploadPlanBook>();
        Uploads = app.Services.GetRequiredService<ContentUploadLog>();
    }

    public HttpClient Client { get; }
    public WatchedStorage Storage { get; }
    public EndpointClock Clock { get; }
    public UploadPlanBook Book { get; }
    public ContentUploadLog Uploads { get; }

    private static string Items => "/brains/b1/storage/" + StorageContentEndpoints.Segment(Key) + "/items/";

    public static async Task<StorageContentHost> Start(string? idPrefix = null)
    {
        var storage = new WatchedStorage(new FakeStorage("Disk"), idPrefix);
        var clock = new EndpointClock();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = "Development",
            ApplicationName = typeof(StorageContentEndpointFacts).Assembly.GetName().Name,
            ContentRootPath = Path.GetTempPath(),
        });
        ConfigureBuilder(builder, storage, clock);
        var app = builder.Build();
        ConfigurePipeline(app);
        await app.StartAsync();
        var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
        return new StorageContentHost(app, client, storage, clock);
    }

    private static void ConfigureBuilder(WebApplicationBuilder builder, WatchedStorage storage, EndpointClock clock)
    {
        builder.WebHost.UseSetting(WebHostDefaults.PreventHostingStartupKey, "true");
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddDataProtection();
        builder.Services.AddSingleton<TimeProvider>(clock);
        builder.Services.AddSingleton(new UploadPlanBook());
        builder.Services.AddSingleton(new ContentUploadLog());
        builder.Services.AddKeyedSingleton<IIdentity>(Capability.Identity.V1Id, new FakeIdentity());
        builder.Services.AddSingleton<Func<BrainId, string, CancellationToken, Task<IStorage>>>((_, key, _) =>
            key == Key ? Task.FromResult<IStorage>(storage) : throw new NotFound(new ItemId(key)));
        builder.Services.AddSingleton<StorageContentGateway>();
    }

    private static void ConfigurePipeline(WebApplication app)
    {
        app.Use(async (http, next) =>
        {
            if (http.Request.Headers.ContainsKey("X-Test-Abort")) { http.Request.Body = new CutStream(http.Request.Body); }
            if (http.Request.Headers.TryGetValue("X-Test-Caller", out var mode))
            {
                var principalId = mode == "app" ? "app:files" : "ada";
                var identity = new ClaimsIdentity([new Claim(SessionClaims.Principal, principalId)], "TestAuth");
                http.User = new ClaimsPrincipal(identity);
            }
            await next(http);
        });
        StorageContentEndpoints.Map(app);
    }

    public string Item(string id) => _app is not null ? StorageContentEndpoints.ContentPath("b1", Key, id) : "";
    public string Content(string folder, string name) => _app is not null ? Items + StorageContentEndpoints.Escape(folder) + "/content/" + Uri.EscapeDataString(name) : "";

    public string TicketPath(string folder, string name, string? planId)
    {
        if (_app is null) { throw new InvalidOperationException(); }
        var path = Items + StorageContentEndpoints.Escape(folder) + "/upload-ticket?name=" + Uri.EscapeDataString(name);
        return string.IsNullOrEmpty(planId) ? path : path + "&planId=" + Uri.EscapeDataString(planId);
    }

    public async Task<string> Ticket(string folder, string name, string? planId) => (await TicketAndUrl(folder, name, planId)).Ticket;

    public async Task<(string Ticket, string Url)> TicketAndUrl(string folder, string name, string? planId)
    {
        var response = await Send(HttpMethod.Post, TicketPath(folder, name, planId), "user");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        return (json.RootElement.GetProperty("ticket").GetString()!, json.RootElement.GetProperty("url").GetString()!);
    }

    public HttpRequestMessage Request(HttpMethod method, string path, string? caller)
    {
        var message = new HttpRequestMessage(method, path);
        if (caller is not null) { message.Headers.Add("X-Test-Caller", caller); }
        if (_app is null) { throw new InvalidOperationException(); }
        return message;
    }

    public HttpRequestMessage Upload(string path, string ticket, byte[] body, string caller = "user")
    {
        var message = Request(HttpMethod.Put, path + "?ticket=" + Uri.EscapeDataString(ticket), caller);
        message.Headers.Add("X-Upload", "1");
        message.Content = new ByteArrayContent(body);
        return message;
    }

    public Task<HttpResponseMessage> Send(HttpMethod method, string path, string? caller)
        => Client.SendAsync(Request(method, path, caller), TestContext.Current.CancellationToken);

    public string Header(HttpResponseMessage response, string name)
    {
        ArgumentNullException.ThrowIfNull(response);
        if (_app is null) { throw new InvalidOperationException(); }
        if (response.Headers.TryGetValues(name, out var values)) { return values.First(); }
        return response.Content.Headers.TryGetValues(name, out var content) ? content.First() : "";
    }

    public async Task<string> Raw(string path, long length)
    {
        var uri = Client.BaseAddress ?? throw new InvalidOperationException("The host has no address.");
        using var tcp = new System.Net.Sockets.TcpClient();
        await tcp.ConnectAsync(uri.Host, uri.Port, TestContext.Current.CancellationToken);
        await using var stream = tcp.GetStream();
        var head = "PUT " + path + " HTTP/1.1\r\nHost: " + uri.Host + ":" + uri.Port
            + "\r\nX-Test-Caller: user\r\nContent-Length: " + length.ToString(System.Globalization.CultureInfo.InvariantCulture)
            + "\r\nConnection: close\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head), TestContext.Current.CancellationToken);
        using var reader = new StreamReader(stream, Encoding.ASCII);
        return await reader.ReadToEndAsync(TestContext.Current.CancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await _app.DisposeAsync();
    }

    internal sealed class EndpointClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    internal sealed class FakeIdentity : IIdentity
    {
        public Task<Account?> ReadAccount(string accountId, CancellationToken cancellationToken = default) => Task.FromResult<Account?>(null);
        public Task<Account?> OwnerOfBrain(string brainId, CancellationToken cancellationToken = default) => Task.FromResult<Account?>(null);
        public Task EnsureAccount(Account account, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<BrainProvision> CreateBrain(string accountId, string principalId, string operationId, string displayName, BrainKind kind, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<BrainProvision> EnsureBrain(Member owner, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<BrainProvision> ProvisionOwner(Member owner, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> IsRegistered(string principalId, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<BrainProvision> RegisterPrincipal(string principalId, string displayName, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<BrainProvision?> CompleteRegistration(string principalId, CancellationToken cancellationToken = default) => Task.FromResult<BrainProvision?>(null);
        public Task<IReadOnlyList<BrainEntry>> BrainsOf(string principalId, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<BrainEntry>>([]);
        public Task<BrainKind> KindOf(string brainScopeId, CancellationToken cancellationToken = default) => Task.FromResult(BrainKind.Personal);
        public Task<bool> BrainExists(string brainScopeId, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<Member?> Membership(string brainScopeId, string principalId, CancellationToken cancellationToken = default)
        {
            if (brainScopeId != "b1") { return Task.FromResult<Member?>(null); }
            return Task.FromResult<Member?>(new Member { PrincipalId = principalId, AccountId = "account1", BrainId = brainScopeId, Role = MemberRole.Owner, DisplayName = "User", JoinedAt = DateTimeOffset.UtcNow });
        }
        public Task<Member?> EnsureMember(Member member, CancellationToken cancellationToken = default) => Task.FromResult<Member?>(member);
        public Task RemoveMember(string brainScopeId, string accountId, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task RemovePrincipalMember(string brainScopeId, string principalId, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
