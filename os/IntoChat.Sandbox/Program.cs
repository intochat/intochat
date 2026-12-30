using IntoChat.Sandbox;
using System.Text.Json.Serialization.Metadata;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Wire;

RuntimeProtocol.Register(new DefaultJsonTypeInfoResolver());

string? stdinEnrollKey = null;
var filteredArgs = new List<string>(args.Length);
var expectStdinEnrollKey = false;
foreach (var arg in args)
{
    if (string.Equals(arg, "--enroll-key-stdin", StringComparison.Ordinal))
    {
        expectStdinEnrollKey = true;
    }
    else
    {
        filteredArgs.Add(arg);
    }
}

if (expectStdinEnrollKey)
{
    stdinEnrollKey = Console.In.ReadLine()?.Trim();
    if (string.IsNullOrEmpty(stdinEnrollKey))
    {
        throw new InvalidOperationException("--enroll-key-stdin was specified, but no enrollment key was provided on standard input.");
    }
}

var builder = WebApplication.CreateBuilder([.. filteredArgs]);

builder.Services.AddHttpClient(SandboxRemoteBrain.CallbackClientName);
builder.Services.AddSingleton(new SandboxEnrollKey(stdinEnrollKey));
builder.Services.AddSingleton<KernelUrlPolicy>();
builder.Services.AddSingleton<SandboxAppHost>();
builder.Services.AddSingleton<SandboxScriptCompiler>();

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.TypeInfoResolverChain.Insert(0, SandboxWireJsonContext.Default);
});

var app = builder.Build();

app.MapGet("/healthz", () => Results.Ok(new { status = "ok", service = "IntoChat.OS.Sandbox" }));

var api = app.MapGroup(string.Empty)
    .AddEndpointFilter(async (ctx, next) =>
    {
        var policy = ctx.HttpContext.RequestServices.GetRequiredService<KernelUrlPolicy>();
        if (!policy.ValidateEnrollKey(ctx.HttpContext))
        {
            return Results.Unauthorized();
        }

        return await next(ctx).ConfigureAwait(false);
    });

api.MapPost("/apps/deploy", async (DeployAppRequest request, KernelUrlPolicy policy, SandboxAppHost host, CancellationToken ct) =>
{
    if (!policy.IsKernelUrlAllowed(request.KernelUrl, out var error))
    {
        return Results.BadRequest(new { error });
    }

    var response = await host.DeployAsync(request, ct).ConfigureAwait(false);
    return Results.Ok(response);
});

api.MapPost("/apps/dispatch", async (DispatchAppRequest request, KernelUrlPolicy policy, SandboxAppHost host, CancellationToken ct) =>
{
    if (!policy.IsKernelUrlAllowed(request.KernelUrl, out var error))
    {
        return Results.BadRequest(new { error });
    }

    var response = await host.DispatchAsync(request, ct).ConfigureAwait(false);
    return Results.Ok(response);
});

api.MapPost("/apps/unload", async (UnloadAppRequest request, SandboxAppHost host) =>
{
    var response = await host.UnloadAsync(request).ConfigureAwait(false);
    return Results.Ok(response);
});

api.MapPost("/compiler/compile", (CompileScriptWireRequest request, SandboxScriptCompiler compiler) =>
{
    var response = compiler.Compile(request);
    return Results.Ok(response);
});

api.MapPost("/rules/evaluate", (EvaluateRuleWireRequest request, SandboxScriptCompiler compiler) =>
{
    var response = compiler.EvaluateRule(request);
    return Results.Ok(response);
});

api.MapPost("/skills/verify", (VerifySkillWireRequest request, SandboxScriptCompiler compiler) =>
{
    var response = compiler.VerifySkill(request);
    return Results.Ok(response);
});

app.Run();
