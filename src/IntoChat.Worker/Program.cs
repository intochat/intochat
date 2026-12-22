using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.Modules.Apps.DevBox;
using IntoChat.Sandbox;
using IntoChat.Sandbox.Compiler;
using IntoChat.Sandbox.DevBox;
using IntoChat.Sandbox.Wire;
using IntoChat.SkillVerifier;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;

var verifierSocket = Environment.GetEnvironmentVariable("SKILL_VERIFIER_UNIX_SOCKET");
if (!string.IsNullOrWhiteSpace(verifierSocket) && string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("SANDBOX_UNIX_SOCKET")))
{
    Environment.SetEnvironmentVariable("SANDBOX_UNIX_SOCKET", verifierSocket);
}

var builder = WebApplication.CreateBuilder(args);
var normalizedUnixSocketPath = SandboxHostSetup.ConfigureTransport(builder);
SandboxHostSetup.RegisterServices(builder);
builder.Services.AddHttpClient("SkillVerifierSandbox");
builder.Services.AddSingleton<IRoslynSandboxBridge>(static sp => HttpRoslynSandboxBridge.FromConfiguration(
    sp.GetRequiredService<IHttpClientFactory>(),
    sp.GetRequiredService<IConfiguration>()));
builder.Services.ConfigureHttpJsonOptions(static options =>
    options.SerializerOptions.TypeInfoResolverChain.Insert(0, SkillVerifierJsonContext.Default));

var app = builder.Build();
var isVerifierMode = !string.IsNullOrWhiteSpace(verifierSocket)
    || args.Any(static a => string.Equals(a, "--mode=verifier", StringComparison.OrdinalIgnoreCase));

IResult HealthStatus(AppSandboxHost host)
    => isVerifierMode
        ? Results.Json(new SkillVerifierHealthResponse("ok"), SkillVerifierJsonContext.Default.SkillVerifierHealthResponse)
        : Results.Json(new SandboxStatusResponse("ok", host.LoadedAppCount), SandboxHostJsonContext.Default.SandboxStatusResponse);

app.MapGet("/health", HealthStatus);
app.MapGet("/alive", HealthStatus);
app.MapGet("/ready", HealthStatus);

var enrollKey = app.Configuration["SANDBOX_ENROLL_KEY"];
var enrollKeyBytes = string.IsNullOrWhiteSpace(enrollKey) ? null : Encoding.UTF8.GetBytes(enrollKey);

var apps = app.MapGroup("/apps");
SandboxHostSetup.RequireSharedSecret(apps, enrollKeyBytes, allowDevBoxHeaders: false);
SandboxHostSetup.MapAppRoutes(apps);

var compiler = app.MapGroup("/compiler");
SandboxHostSetup.RequireSharedSecret(compiler, enrollKeyBytes, allowDevBoxHeaders: false);
compiler.MapPost("/compile", (CompileScriptWireRequest request, SandboxScriptCompiler svc) =>
    Results.Json(svc.Compile(request), SandboxWireJsonContext.Default.CompileScriptWireResponse));

var rules = app.MapGroup("/rules");
SandboxHostSetup.RequireSharedSecret(rules, enrollKeyBytes, allowDevBoxHeaders: false);
rules.MapPost("/evaluate", async (EvaluateRuleWireRequest request, SandboxRuleExecutor executor, CancellationToken ct) =>
    Results.Json(await executor.EvaluateAsync(request, ct).ConfigureAwait(false), SandboxWireJsonContext.Default.EvaluateRuleWireResponse));

var verifierKey = app.Configuration["SKILL_VERIFIER_ENROLL_KEY"] ?? enrollKey;
var verifierKeyBytes = string.IsNullOrWhiteSpace(verifierKey) ? null : Encoding.UTF8.GetBytes(verifierKey);
var skills = app.MapGroup("/skills");
SandboxHostSetup.RequireSharedSecret(skills, verifierKeyBytes, allowDevBoxHeaders: false);
skills.MapPost("/verify", async (VerifySkillWireRequest request, IRoslynSandboxBridge bridge, ILoggerFactory loggerFactory, CancellationToken ct) =>
{
    var result = await SkillVerifierEngine.VerifyAsync(request, bridge, loggerFactory.CreateLogger("IntoChat.SkillVerifier"), ct).ConfigureAwait(false);
    return Results.Json(result, SandboxWireJsonContext.Default.VerifySkillWireResponse);
});

var devBoxToken = app.Configuration["DEVBOX_AGENT_TOKEN"];
var devBoxTokenBytes = !string.IsNullOrWhiteSpace(devBoxToken) ? Encoding.UTF8.GetBytes(devBoxToken) : enrollKeyBytes;
var devboxApi = app.MapGroup("/devbox/v1");
SandboxHostSetup.RequireSharedSecret(devboxApi, devBoxTokenBytes, allowDevBoxHeaders: true);
devboxApi.MapPost("/execute", async (DevBoxAgentRequest request, DevBoxWorkspaceEngine engine, CancellationToken ct) =>
    Results.Ok(await engine.ExecuteAsync(request, ct).ConfigureAwait(false)));

var devboxPreview = app.Map("/preview/{sessionKey}/{resource}/{**restPath}", (
    HttpContext http, string sessionKey, string resource, string? restPath, DevBoxAspireSupervisor supervisor, CancellationToken ct) =>
    supervisor.ProxyPreviewAsync(http, sessionKey, resource, restPath, ct));
SandboxHostSetup.RequireSharedSecret(devboxPreview, devBoxTokenBytes, allowDevBoxHeaders: true);

SandboxHostSetup.RegisterStartupBanner(app, normalizedUnixSocketPath);
RegisterVerifierBannerIfNeeded(app, normalizedUnixSocketPath, isVerifierMode);
await app.RunAsync().ConfigureAwait(false);

static void RegisterVerifierBannerIfNeeded(WebApplication app, string? normalizedUnixSocketPath, bool emit)
{
    if (!emit) { return; }
    app.Lifetime.ApplicationStarted.Register(() =>
    {
        if (!string.IsNullOrWhiteSpace(normalizedUnixSocketPath))
        {
            Console.WriteLine($"SKILL_VERIFIER_LISTENING={AppSandboxHost.ToUnixUri(normalizedUnixSocketPath)}");
            Console.Out.Flush();
            return;
        }
        foreach (var address in app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()?.Addresses ?? [])
        {
            Console.WriteLine($"SKILL_VERIFIER_LISTENING={address}");
        }
        Console.Out.Flush();
    });
}

namespace IntoChat.SkillVerifier
{
    internal sealed record SkillVerifierHealthResponse(string Status);

    [JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
    [JsonSerializable(typeof(SkillVerifierHealthResponse))]
    internal sealed partial class SkillVerifierJsonContext : JsonSerializerContext;
}
