using System.Text;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Sandbox;
using IntoChat.OS.Sandbox.Compiler;
using IntoChat.OS.Sandbox.DevBox;
using IntoChat.OS.Sandbox.Roslyn;
using IntoChat.OS.Sandbox.Wasm;
using IntoChat.OS.Sandbox.Wire;

var builder = WebApplication.CreateBuilder(args);
var normalizedUnixSocketPath = SandboxHostSetup.ConfigureTransport(builder);
SandboxHostSetup.RegisterServices(builder);

var app = builder.Build();

static IResult HealthStatus(AppSandboxHost host)
    => Results.Json(new SandboxStatusResponse("ok", host.LoadedAppCount), SandboxHostJsonContext.Default.SandboxStatusResponse);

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

var roslyn = app.MapGroup("/roslyn");
SandboxHostSetup.RequireSharedSecret(roslyn, enrollKeyBytes, allowDevBoxHeaders: false);
SandboxRoslynRoutes.MapEndpoints(roslyn);

var wasm = app.MapGroup("/wasm");
SandboxHostSetup.RequireSharedSecret(wasm, enrollKeyBytes, allowDevBoxHeaders: false);
wasm.MapPost("/execute", (ExecuteWasmWireRequest request, WasmSynapseSandboxRunner runner) =>
    Results.Json(
        runner.ExecuteBase64(request.ModuleId, request.WasmBinaryBase64, request.Entrypoint, request.MaxFuel, request.RequireOutOfProcessIsolation),
        SandboxHostJsonContext.Default.WasmSynapseExecutionResult));

var devBoxToken = app.Configuration["DEVBOX_AGENT_TOKEN"];
var devBoxTokenBytes = !string.IsNullOrWhiteSpace(devBoxToken) ? Encoding.UTF8.GetBytes(devBoxToken) : enrollKeyBytes;

var devboxApi = app.MapGroup("/devbox/v1");
SandboxHostSetup.RequireSharedSecret(devboxApi, devBoxTokenBytes, allowDevBoxHeaders: true);
devboxApi.MapPost("/execute", async (DevBoxAgentRequest request, DevBoxWorkspaceEngine engine, CancellationToken ct) =>
    Results.Ok(await engine.ExecuteAsync(request, ct).ConfigureAwait(false)));

var devboxPreview = app.Map("/preview/{sessionKey}/{resource}/{**restPath}", (
    HttpContext http,
    string sessionKey,
    string resource,
    string? restPath,
    DevBoxAspireSupervisor supervisor,
    CancellationToken ct) => supervisor.ProxyPreviewAsync(http, sessionKey, resource, restPath, ct));
SandboxHostSetup.RequireSharedSecret(devboxPreview, devBoxTokenBytes, allowDevBoxHeaders: true);

SandboxHostSetup.RegisterStartupBanner(app, normalizedUnixSocketPath);
await app.RunAsync().ConfigureAwait(false);
