using System.Security.Cryptography;
using System.Text;
using DigitalBrain.Capabilities.Http;
using IntoChat.DevBox.Agent;
using IntoChat.OS.Host.ServiceDefaults;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using Microsoft.Extensions.DependencyInjection.Extensions;

var builder = WebApplication.CreateBuilder(args);

var configuredUrls = Environment.GetEnvironmentVariable("ASPNETCORE_URLS");
if (string.IsNullOrWhiteSpace(configuredUrls))
{
    var port = Environment.GetEnvironmentVariable("PORT");
    var listenUrl = int.TryParse(port, out var portNumber) && portNumber > 0
        ? $"http://0.0.0.0:{portNumber}"
        : "http://0.0.0.0:8080";
    builder.WebHost.UseUrls(listenUrl);
}

builder.Services.AddSingleton(TimeProvider.System);
EgressHosting.AddOsEgressHost(builder.Services, builder.Configuration);
builder.Services.AddEgressClient("devbox.preview", EgressPolicy.LoopbackAllowed);
RoslynModule.ConfigureServices(builder.Services, builder.Configuration);
builder.Services.RemoveAll<IHostedService>();
builder.Services.AddSingleton<DevBoxAspireSupervisor>();
builder.Services.AddSingleton<DevBoxWorkspaceEngine>();

builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.TypeInfoResolverChain.Insert(0, DevBoxWireJson.Default));

var app = builder.Build();

static IResult HealthStatus() => Results.Ok(new { status = "ok", service = "intochat-devbox-agent" });

app.MapGet("/health", HealthStatus);
app.MapGet("/alive", HealthStatus);
app.MapGet("/ready", HealthStatus);

var agentToken = app.Configuration["DEVBOX_AGENT_TOKEN"];
var agentTokenBytes = string.IsNullOrEmpty(agentToken) ? null : Encoding.UTF8.GetBytes(agentToken);

var api = app.MapGroup("/devbox/v1");
if (agentTokenBytes is not null)
{
    api.AddEndpointFilter(async (context, next) =>
    {
        if (!context.HttpContext.Request.Headers.TryGetValue("X-DevBox-Token", out var provided)
            || provided.Count != 1)
        {
            return Results.Unauthorized();
        }

        var providedBytes = Encoding.UTF8.GetBytes(provided[0] ?? string.Empty);
        if (providedBytes.Length != agentTokenBytes.Length
            || !CryptographicOperations.FixedTimeEquals(providedBytes, agentTokenBytes))
        {
            return Results.Unauthorized();
        }

        return await next(context).ConfigureAwait(false);
    });
}

api.MapPost("/execute", async (DevBoxAgentRequest request, DevBoxWorkspaceEngine engine, CancellationToken ct) =>
{
    var response = await engine.ExecuteAsync(request, ct).ConfigureAwait(false);
    return Results.Ok(response);
});

app.Map("/preview/{sessionKey}/{resource}/{**restPath}", (
    HttpContext http,
    string sessionKey,
    string resource,
    string? restPath,
    DevBoxAspireSupervisor supervisor,
    CancellationToken ct) => supervisor.ProxyPreviewAsync(http, sessionKey, resource, restPath, ct));

await app.RunAsync().ConfigureAwait(false);
