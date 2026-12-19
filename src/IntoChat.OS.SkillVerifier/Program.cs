using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using IntoChat.OS.Sandbox.Wire;
using IntoChat.OS.SkillVerifier;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Server.Kestrel.Core;

var builder = WebApplication.CreateBuilder(args);
var normalizedUnixSocketPath = ConfigureHosting(builder);
ConfigureServices(builder);

var app = builder.Build();
MapEndpoints(app);
RegisterStartupBanner(app, normalizedUnixSocketPath);
await app.RunAsync().ConfigureAwait(false);

static string? ConfigureHosting(WebApplicationBuilder builder)
{
    var unixSocketPath = builder.Configuration["SKILL_VERIFIER_UNIX_SOCKET"]
        ?? builder.Configuration["SANDBOX_UNIX_SOCKET"]
        ?? Environment.GetEnvironmentVariable("SKILL_VERIFIER_UNIX_SOCKET")
        ?? Environment.GetEnvironmentVariable("SANDBOX_UNIX_SOCKET");
    if (!string.IsNullOrWhiteSpace(unixSocketPath))
    {
        var fullPath = Path.GetFullPath(unixSocketPath.Trim());
        PrepareUnixSocket(fullPath);
        builder.WebHost.UseUrls();
        builder.WebHost.ConfigureKestrel(kestrel =>
            kestrel.ListenUnixSocket(fullPath, static listen => listen.Protocols = HttpProtocols.Http1AndHttp2));
        return fullPath;
    }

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

    return null;
}

static void PrepareUnixSocket(string fullPath)
{
    var socketDir = Path.GetDirectoryName(fullPath);
    if (!string.IsNullOrWhiteSpace(socketDir))
    {
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(socketDir);
        }
        else
        {
            Directory.CreateDirectory(socketDir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    if (File.Exists(fullPath))
    {
        File.Delete(fullPath);
    }
}

static void ConfigureServices(WebApplicationBuilder builder)
{
    builder.Services.AddSingleton(TimeProvider.System);
    builder.Services.AddHttpClient("SkillVerifierSandbox");
    builder.Services.AddSingleton<IRoslynSandboxBridge>(static sp => HttpRoslynSandboxBridge.FromConfiguration(
        sp.GetRequiredService<IHttpClientFactory>(),
        sp.GetRequiredService<IConfiguration>()));
    builder.Services.ConfigureHttpJsonOptions(static options =>
    {
        options.SerializerOptions.TypeInfoResolverChain.Insert(0, RoslynWireJsonContext.Default);
        options.SerializerOptions.TypeInfoResolverChain.Insert(0, SandboxWireJsonContext.Default);
        options.SerializerOptions.TypeInfoResolverChain.Insert(0, SkillVerifierJsonContext.Default);
    });
}

static void MapEndpoints(WebApplication app)
{
    app.MapGet("/health", static () => HealthResult());
    app.MapGet("/alive", static () => HealthResult());
    app.MapGet("/ready", static () => HealthResult());

    var enrollKey = app.Configuration["SKILL_VERIFIER_ENROLL_KEY"] ?? app.Configuration["SANDBOX_ENROLL_KEY"];
    var enrollKeyBytes = string.IsNullOrWhiteSpace(enrollKey) ? null : Encoding.UTF8.GetBytes(enrollKey);

    var skills = app.MapGroup("/skills");
    RequireSharedSecret(skills, enrollKeyBytes);
    skills.MapPost("/verify", async (
        VerifySkillWireRequest request,
        IRoslynSandboxBridge bridge,
        ILoggerFactory loggerFactory,
        CancellationToken ct) =>
    {
        var result = await SkillVerifierEngine.VerifyAsync(
            request,
            bridge,
            loggerFactory.CreateLogger("IntoChat.OS.SkillVerifier"),
            ct).ConfigureAwait(false);
        return Results.Json(result, SandboxWireJsonContext.Default.VerifySkillWireResponse);
    });
}

static IResult HealthResult()
    => Results.Json(new SkillVerifierHealthResponse("ok"), SkillVerifierJsonContext.Default.SkillVerifierHealthResponse);

static void RequireSharedSecret(RouteGroupBuilder group, byte[]? expectedKeyBytes)
{
    if (expectedKeyBytes is null || expectedKeyBytes.Length == 0)
    {
        group.AddEndpointFilter(static (_, _) => ValueTask.FromResult<object?>(Results.Unauthorized()));
        return;
    }

    group.AddEndpointFilter(async (context, next) =>
    {
        if (!context.HttpContext.Request.Headers.TryGetValue("X-Sandbox-Enroll-Key", out var provided) || provided.Count != 1)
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

static void RegisterStartupBanner(WebApplication app, string? normalizedUnixSocketPath)
{
    app.Lifetime.ApplicationStarted.Register(() => EmitStartupBanner(app, normalizedUnixSocketPath));
}

static void EmitStartupBanner(WebApplication app, string? normalizedUnixSocketPath)
{
    if (!string.IsNullOrWhiteSpace(normalizedUnixSocketPath))
    {
        if (!OperatingSystem.IsWindows() && File.Exists(normalizedUnixSocketPath))
        {
            File.SetUnixFileMode(normalizedUnixSocketPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        var normalized = Path.GetFullPath(normalizedUnixSocketPath).Replace('\\', '/');
        var unixUri = normalized.StartsWith('/') ? $"unix://{normalized}" : $"unix:///{normalized}";
        Console.WriteLine($"SKILL_VERIFIER_LISTENING={unixUri}");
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
        Console.WriteLine($"SKILL_VERIFIER_LISTENING={address}");
    }

    Console.Out.Flush();
}

namespace IntoChat.OS.SkillVerifier
{
    internal sealed record SkillVerifierHealthResponse(string Status);

    [JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
    [JsonSerializable(typeof(SkillVerifierHealthResponse))]
    internal sealed partial class SkillVerifierJsonContext : JsonSerializerContext;
}
