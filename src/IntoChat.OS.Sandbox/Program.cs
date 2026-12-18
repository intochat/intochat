using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using DigitalBrain.Capabilities.Http;
using IntoChat.OS.Host.ServiceDefaults;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using IntoChat.OS.Sandbox;
using IntoChat.OS.Sandbox.Compiler;
using IntoChat.OS.Sandbox.DevBox;
using IntoChat.OS.Sandbox.Roslyn;
using IntoChat.OS.Sandbox.Wire;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Server.Kestrel.Core;

var builder = WebApplication.CreateBuilder(args);

var unixSocketPath = builder.Configuration["SANDBOX_UNIX_SOCKET"]
    ?? Environment.GetEnvironmentVariable("SANDBOX_UNIX_SOCKET");
string? normalizedUnixSocketPath = null;
if (!string.IsNullOrWhiteSpace(unixSocketPath))
{
    normalizedUnixSocketPath = Path.GetFullPath(unixSocketPath.Trim());
    var socketDir = Path.GetDirectoryName(normalizedUnixSocketPath);
    if (!string.IsNullOrWhiteSpace(socketDir))
    {
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(socketDir);
        }
        else
        {
            const UnixFileMode ownerDir = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
            Directory.CreateDirectory(socketDir, ownerDir);
        }
    }

    if (File.Exists(normalizedUnixSocketPath))
    {
        File.Delete(normalizedUnixSocketPath);
    }

    builder.WebHost.UseUrls();
    builder.WebHost.ConfigureKestrel(kestrel =>
    {
        kestrel.ListenUnixSocket(normalizedUnixSocketPath, listen => listen.Protocols = HttpProtocols.Http1AndHttp2);
    });
}
else
{
    var configuredUrls = builder.Configuration[WebHostDefaults.ServerUrlsKey]
        ?? Environment.GetEnvironmentVariable("ASPNETCORE_URLS");
    if (string.IsNullOrWhiteSpace(configuredUrls))
    {
        var port = Environment.GetEnvironmentVariable("PORT");
        var listenUrl = int.TryParse(port, out var portNumber) && portNumber > 0
            ? $"http://0.0.0.0:{portNumber}"
            : "http://0.0.0.0:8080";
        builder.WebHost.UseUrls(listenUrl);
    }
}

var kernelUds = builder.Configuration["SANDBOX_KERNEL_UDS"]
    ?? Environment.GetEnvironmentVariable("SANDBOX_KERNEL_UDS");
var kernelUrl = builder.Configuration["SANDBOX_KERNEL_URL"];
if (string.IsNullOrWhiteSpace(kernelUds) && AppSandboxHost.TryExtractUnixSocketPath(kernelUrl, out var parsedKernelUds))
{
    kernelUds = parsedKernelUds;
}

var sandboxKernelHttp = builder.Services.AddHttpClient("SandboxKernel", client =>
{
    if (!string.IsNullOrWhiteSpace(kernelUds))
    {
        client.BaseAddress = new Uri("http://localhost", UriKind.Absolute);
    }
    else if (!string.IsNullOrWhiteSpace(kernelUrl)
        && Uri.TryCreate(kernelUrl, UriKind.Absolute, out var baseUri))
    {
        client.BaseAddress = baseUri;
    }
});
if (!string.IsNullOrWhiteSpace(kernelUds))
{
    var boundKernelSocket = Path.GetFullPath(kernelUds);
    sandboxKernelHttp.ConfigurePrimaryHttpMessageHandler(() => Egress.UnixSocketHandler(boundKernelSocket));
}

builder.Services.AddSingleton(sp =>
{
    var factory = sp.GetRequiredService<IHttpClientFactory>();
    var config = sp.GetRequiredService<IConfiguration>();
    var logger = sp.GetRequiredService<ILogger<AppSandboxHost>>();
    return new AppSandboxHost(factory.CreateClient("SandboxKernel"), config, logger);
});
builder.Services.AddSingleton<SandboxScriptCompiler>();
builder.Services.AddSingleton<SandboxRuleExecutor>(sp => new SandboxRuleExecutor(sp.GetRequiredService<SandboxScriptCompiler>()));
builder.Services.AddSingleton<SandboxRoslynHost>(sp => new SandboxRoslynHost(
    loggerFactory: sp.GetRequiredService<ILoggerFactory>(),
    scriptCompiler: sp.GetRequiredService<SandboxScriptCompiler>(),
    ruleExecutor: sp.GetRequiredService<SandboxRuleExecutor>()));

builder.Services.AddSingleton(TimeProvider.System);
EgressHosting.AddOsEgressHost(builder.Services, builder.Configuration);
builder.Services.AddEgressClient("devbox.preview", EgressPolicy.LoopbackAllowed);
builder.Services.AddSingleton<IDevBoxRoslynEngine, DevBoxRoslynService>();
builder.Services.AddSingleton<DevBoxAspireSupervisor>();
builder.Services.AddSingleton<DevBoxWorkspaceEngine>();

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.TypeInfoResolverChain.Insert(0, DevBoxWireJson.Default);
    options.SerializerOptions.TypeInfoResolverChain.Insert(0, RoslynWireJsonContext.Default);
    options.SerializerOptions.TypeInfoResolverChain.Insert(0, SandboxWireJsonContext.Default);
    options.SerializerOptions.TypeInfoResolverChain.Insert(0, SandboxHostJsonContext.Default);
});

var app = builder.Build();

static IResult HealthStatus(AppSandboxHost host)
    => Results.Json(new SandboxStatusResponse("ok", host.LoadedAppCount), SandboxHostJsonContext.Default.SandboxStatusResponse);

app.MapGet("/health", HealthStatus);
app.MapGet("/alive", HealthStatus);
app.MapGet("/ready", HealthStatus);

var enrollKey = app.Configuration["SANDBOX_ENROLL_KEY"];
var enrollKeyBytes = string.IsNullOrEmpty(enrollKey) ? null : Encoding.UTF8.GetBytes(enrollKey);

static void RequireEnrollKey(RouteGroupBuilder group, byte[]? expectedKeyBytes)
{
    if (expectedKeyBytes is null)
    {
        return;
    }

    group.AddEndpointFilter(async (context, next) =>
    {
        if (!context.HttpContext.Request.Headers.TryGetValue("X-Sandbox-Enroll-Key", out var provided)
            || provided.Count != 1)
        {
            return Results.Unauthorized();
        }

        var providedBytes = Encoding.UTF8.GetBytes(provided[0] ?? string.Empty);
        if (providedBytes.Length != expectedKeyBytes.Length
            || !CryptographicOperations.FixedTimeEquals(providedBytes, expectedKeyBytes))
        {
            return Results.Unauthorized();
        }

        return await next(context).ConfigureAwait(false);
    });
}

var apps = app.MapGroup("/apps");
RequireEnrollKey(apps, enrollKeyBytes);

apps.MapPost("/deploy", async (DeployAppRequest request, AppSandboxHost host, CancellationToken cancellationToken) =>
{
    if (string.IsNullOrWhiteSpace(request.BrainId)
        || string.IsNullOrWhiteSpace(request.AppKey)
        || string.IsNullOrWhiteSpace(request.AssemblyBase64))
    {
        return Results.Json(
            new SandboxErrorResponse("BrainId, AppKey, and AssemblyBase64 are required."),
            SandboxHostJsonContext.Default.SandboxErrorResponse,
            statusCode: StatusCodes.Status400BadRequest);
    }

    try
    {
        var response = await host.DeployAsync(request, cancellationToken).ConfigureAwait(false);
        return Results.Ok(response);
    }
    catch (FileLoadException error)
    {
        return Results.Json(
            new SandboxDisallowedAssemblyResponse(error.Message, "DisallowedAssembly", error.FileName),
            SandboxHostJsonContext.Default.SandboxDisallowedAssemblyResponse,
            statusCode: StatusCodes.Status422UnprocessableEntity);
    }
    catch (Exception error) when (error is BadImageFormatException or InvalidOperationException or ArgumentException)
    {
        return Results.Json(
            new SandboxTypedErrorResponse(error.Message, error.GetType().Name),
            SandboxHostJsonContext.Default.SandboxTypedErrorResponse,
            statusCode: StatusCodes.Status400BadRequest);
    }
});

apps.MapPost("/dispatch", async (DispatchAppRequest request, AppSandboxHost host, CancellationToken cancellationToken) =>
{
    if (string.IsNullOrWhiteSpace(request.BrainId)
        || string.IsNullOrWhiteSpace(request.AppKey)
        || string.IsNullOrWhiteSpace(request.Kind))
    {
        return Results.Json(
            new SandboxErrorResponse("BrainId, AppKey, and Kind are required."),
            SandboxHostJsonContext.Default.SandboxErrorResponse,
            statusCode: StatusCodes.Status400BadRequest);
    }

    try
    {
        var response = await host.DispatchAsync(request, cancellationToken).ConfigureAwait(false);
        return Results.Ok(response);
    }
    catch (KeyNotFoundException ex)
    {
        return Results.Json(
            new SandboxErrorResponse(ex.Message),
            SandboxHostJsonContext.Default.SandboxErrorResponse,
            statusCode: StatusCodes.Status404NotFound);
    }
});

apps.MapPost("/unload", async (UnloadAppRequest request, AppSandboxHost host, CancellationToken cancellationToken) =>
{
    if (string.IsNullOrWhiteSpace(request.BrainId) || string.IsNullOrWhiteSpace(request.AppKey))
    {
        return Results.Json(
            new SandboxErrorResponse("BrainId and AppKey are required."),
            SandboxHostJsonContext.Default.SandboxErrorResponse,
            statusCode: StatusCodes.Status400BadRequest);
    }

    var response = await host.UnloadAsync(request.BrainId, request.AppKey, cancellationToken).ConfigureAwait(false);
    return Results.Ok(response);
});

var compiler = app.MapGroup("/compiler");
RequireEnrollKey(compiler, enrollKeyBytes);
compiler.MapPost("/compile", (CompileScriptWireRequest request, SandboxScriptCompiler svc) =>
    Results.Json(svc.Compile(request), SandboxWireJsonContext.Default.CompileScriptWireResponse));

var rules = app.MapGroup("/rules");
RequireEnrollKey(rules, enrollKeyBytes);
rules.MapPost("/evaluate", async (EvaluateRuleWireRequest request, SandboxRuleExecutor executor, CancellationToken ct) =>
    Results.Json(await executor.EvaluateAsync(request, ct).ConfigureAwait(false), SandboxWireJsonContext.Default.EvaluateRuleWireResponse));

var skills = app.MapGroup("/skills");
RequireEnrollKey(skills, enrollKeyBytes);
skills.MapPost("/verify", async (VerifySkillWireRequest request, SandboxRoslynHost host, CancellationToken ct) =>
    Results.Json(await host.VerifySkillAsync(request, ct).ConfigureAwait(false), SandboxWireJsonContext.Default.VerifySkillWireResponse));

var roslyn = app.MapGroup("/roslyn");
RequireEnrollKey(roslyn, enrollKeyBytes);
roslyn.MapPost("/{operation}", (string operation, HttpContext http, SandboxRoslynHost host, CancellationToken cancellationToken) =>
    host.DispatchHttpAsync(operation, http, cancellationToken));

var devBoxToken = app.Configuration["DEVBOX_AGENT_TOKEN"];
var devBoxTokenBytes = !string.IsNullOrWhiteSpace(devBoxToken)
    ? Encoding.UTF8.GetBytes(devBoxToken)
    : enrollKeyBytes;

static bool IsAuthorizedDevBoxRequest(HttpContext http, byte[] expectedBytes)
{
    static bool Matches(string? candidate, byte[] expected)
    {
        var bytes = Encoding.UTF8.GetBytes(candidate ?? string.Empty);
        return bytes.Length == expected.Length && CryptographicOperations.FixedTimeEquals(bytes, expected);
    }

    if (http.Request.Headers.TryGetValue("X-DevBox-Token", out var provided) && provided.Count == 1)
    {
        return Matches(provided[0], expectedBytes);
    }

    if (http.Request.Headers.TryGetValue("X-Sandbox-Enroll-Key", out var enroll) && enroll.Count == 1)
    {
        return Matches(enroll[0], expectedBytes);
    }

    if (http.Request.Headers.TryGetValue("Authorization", out var authHeaders) && authHeaders.Count == 1)
    {
        var rawAuth = authHeaders[0] ?? string.Empty;
        if (rawAuth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            return Matches(rawAuth["Bearer ".Length..].Trim(), expectedBytes);
        }
    }

    return false;
}

static void RequireDevBoxToken(IEndpointConventionBuilder endpointBuilder, byte[]? expectedBytes)
{
    if (expectedBytes is null)
    {
        return;
    }

    endpointBuilder.AddEndpointFilter(async (context, next) =>
    {
        if (!IsAuthorizedDevBoxRequest(context.HttpContext, expectedBytes))
        {
            return Results.Unauthorized();
        }

        return await next(context).ConfigureAwait(false);
    });
}

var devboxApi = app.MapGroup("/devbox/v1");
RequireDevBoxToken(devboxApi, devBoxTokenBytes);
devboxApi.MapPost("/execute", async (DevBoxAgentRequest request, DevBoxWorkspaceEngine engine, CancellationToken ct) =>
{
    var response = await engine.ExecuteAsync(request, ct).ConfigureAwait(false);
    return Results.Ok(response);
});

var devboxPreview = app.Map("/preview/{sessionKey}/{resource}/{**restPath}", (
    HttpContext http,
    string sessionKey,
    string resource,
    string? restPath,
    DevBoxAspireSupervisor supervisor,
    CancellationToken ct) => supervisor.ProxyPreviewAsync(http, sessionKey, resource, restPath, ct));
RequireDevBoxToken(devboxPreview, devBoxTokenBytes);

app.Lifetime.ApplicationStarted.Register(() =>
{
    if (!string.IsNullOrWhiteSpace(normalizedUnixSocketPath))
    {
        if (!OperatingSystem.IsWindows() && File.Exists(normalizedUnixSocketPath))
        {
            File.SetUnixFileMode(normalizedUnixSocketPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        var unixUri = AppSandboxHost.ToUnixUri(normalizedUnixSocketPath);
        Console.WriteLine($"SANDBOX_LISTENING={unixUri}");
        Console.Out.Flush();
        return;
    }

    var addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()?.Addresses;
    if (addresses is null)
    {
        return;
    }

    foreach (var address in addresses)
    {
        Console.WriteLine($"SANDBOX_LISTENING={address}");
    }

    Console.Out.Flush();
});

await app.RunAsync().ConfigureAwait(false);
