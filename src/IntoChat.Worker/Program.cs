using System.Text;
using IntoChat.Sandbox;
using IntoChat.Sandbox.Compiler;
using IntoChat.Sandbox.Wire;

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
SandboxHostSetup.RequireSharedSecret(apps, enrollKeyBytes);
SandboxHostSetup.MapAppRoutes(apps);

var compiler = app.MapGroup("/compiler");
SandboxHostSetup.RequireSharedSecret(compiler, enrollKeyBytes);
compiler.MapPost("/compile", (CompileScriptWireRequest request, SandboxScriptCompiler svc) =>
    Results.Json(svc.Compile(request), SandboxWireJsonContext.Default.CompileScriptWireResponse));

var rules = app.MapGroup("/rules");
SandboxHostSetup.RequireSharedSecret(rules, enrollKeyBytes);
rules.MapPost("/evaluate", async (EvaluateRuleWireRequest request, SandboxRuleExecutor executor, CancellationToken ct) =>
    Results.Json(await executor.EvaluateAsync(request, ct).ConfigureAwait(false), SandboxWireJsonContext.Default.EvaluateRuleWireResponse));

SandboxHostSetup.RegisterStartupBanner(app, normalizedUnixSocketPath);
await app.RunAsync().ConfigureAwait(false);
