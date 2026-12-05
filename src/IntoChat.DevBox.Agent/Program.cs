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
if (!app.Environment.IsDevelopment() && string.IsNullOrWhiteSpace(agentToken))
{
    throw new InvalidOperationException("DEVBOX_AGENT_TOKEN must be configured when running IntoChat.DevBox.Agent outside Development.");
}

var agentTokenBytes = string.IsNullOrWhiteSpace(agentToken) ? null : Encoding.UTF8.GetBytes(agentToken);

static bool ConstantTimeMatches(string? candidate, byte[] expectedBytes)
{
    var candidateBytes = Encoding.UTF8.GetBytes(candidate ?? string.Empty);
    return candidateBytes.Length == expectedBytes.Length
        && CryptographicOperations.FixedTimeEquals(candidateBytes, expectedBytes);
}

static bool IsAuthorizedRequest(HttpContext http, byte[] expectedBytes)
{
    if (http.Request.Headers.TryGetValue("X-DevBox-Token", out var provided))
    {
        return provided.Count == 1 && ConstantTimeMatches(provided[0], expectedBytes);
    }

    if (http.Request.Headers.TryGetValue("Authorization", out var authHeaders) && authHeaders.Count == 1)
    {
        var rawAuth = authHeaders[0] ?? string.Empty;
        if (rawAuth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            return ConstantTimeMatches(rawAuth["Bearer ".Length..].Trim(), expectedBytes);
        }
    }

    return false;
}

static void RequireDevBoxToken(IEndpointConventionBuilder builder, byte[]? expectedBytes)
{
    if (expectedBytes is null)
    {
        return;
    }

    builder.AddEndpointFilter(async (context, next) =>
    {
        if (!IsAuthorizedRequest(context.HttpContext, expectedBytes))
        {
            return Results.Unauthorized();
        }

        return await next(context).ConfigureAwait(false);
    });
}

var api = app.MapGroup("/devbox/v1");
RequireDevBoxToken(api, agentTokenBytes);

api.MapPost("/execute", async (DevBoxAgentRequest request, DevBoxWorkspaceEngine engine, CancellationToken ct) =>
{
    var response = await engine.ExecuteAsync(request, ct).ConfigureAwait(false);
    return Results.Ok(response);
});

var preview = app.Map("/preview/{sessionKey}/{resource}/{**restPath}", (
    HttpContext http,
    string sessionKey,
    string resource,
    string? restPath,
    DevBoxAspireSupervisor supervisor,
    CancellationToken ct) => supervisor.ProxyPreviewAsync(http, sessionKey, resource, restPath, ct));
RequireDevBoxToken(preview, agentTokenBytes);

await app.RunAsync().ConfigureAwait(false);
