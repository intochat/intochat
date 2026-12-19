using System.Security.Cryptography;
using System.Text;
using DigitalBrain.Capabilities.Http;
using IntoChat.OS.Host.ServiceDefaults;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using IntoChat.OS.Sandbox.Compiler;
using IntoChat.OS.Sandbox.DevBox;
using IntoChat.OS.Sandbox.Roslyn;
using IntoChat.OS.Sandbox.Wasm;
using IntoChat.OS.Sandbox.Wire;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Server.Kestrel.Core;

namespace IntoChat.OS.Sandbox;

internal static class SandboxHostSetup
{
    public static string? ConfigureTransport(WebApplicationBuilder builder)
    {
        var unixSocketPath = builder.Configuration["SANDBOX_UNIX_SOCKET"] ?? Environment.GetEnvironmentVariable("SANDBOX_UNIX_SOCKET");
        if (!string.IsNullOrWhiteSpace(unixSocketPath))
        {
            var normalized = Path.GetFullPath(unixSocketPath.Trim());
            PrepareSocketDirectory(normalized);
            builder.WebHost.UseUrls();
            builder.WebHost.ConfigureKestrel(kestrel =>
                kestrel.ListenUnixSocket(normalized, listen => listen.Protocols = HttpProtocols.Http1AndHttp2));
            return normalized;
        }

        var configuredUrls = builder.Configuration[WebHostDefaults.ServerUrlsKey] ?? Environment.GetEnvironmentVariable("ASPNETCORE_URLS");
        if (string.IsNullOrWhiteSpace(configuredUrls))
        {
            var port = Environment.GetEnvironmentVariable("PORT");
            var listenUrl = int.TryParse(port, out var portNumber) && portNumber > 0 ? $"http://0.0.0.0:{portNumber}" : "http://0.0.0.0:8080";
            builder.WebHost.UseUrls(listenUrl);
        }

        return null;
    }

    public static void RegisterServices(WebApplicationBuilder builder)
    {
        ConfigureKernelHttpClient(builder);
        builder.Services.AddHttpForwarder();
        builder.Services.AddSingleton(sp => new AppSandboxHost(
            sp.GetRequiredService<IHttpClientFactory>().CreateClient("SandboxKernel"),
            sp.GetRequiredService<IConfiguration>(),
            sp.GetRequiredService<ILogger<AppSandboxHost>>()));
        builder.Services.AddSingleton<SandboxScriptCompiler>();
        builder.Services.AddSingleton<SandboxRuleExecutor>(sp => new SandboxRuleExecutor(sp.GetRequiredService<SandboxScriptCompiler>()));
        builder.Services.AddSingleton<WasmSynapseSandboxRunner>();
        builder.Services.AddSingleton<MSBuildSolutionLoader>();
        builder.Services.AddSingleton<SandboxRoslynHost>(sp => new SandboxRoslynHost(
            solutionLoader: sp.GetRequiredService<MSBuildSolutionLoader>(),
            loggerFactory: sp.GetRequiredService<ILoggerFactory>(),
            scriptCompiler: sp.GetRequiredService<SandboxScriptCompiler>(),
            ruleExecutor: sp.GetRequiredService<SandboxRuleExecutor>()));
        builder.Services.AddSingleton(TimeProvider.System);
        EgressHosting.AddOsEgressHost(builder.Services, builder.Configuration);
        builder.Services.AddEgressClient("devbox.preview", EgressPolicy.LoopbackAllowed);
        builder.Services.AddSingleton<IDevBoxRoslynEngine, DevBoxRoslynAdapter>();
        builder.Services.AddSingleton<DevBoxAspireSupervisor>();
        builder.Services.AddSingleton<DevBoxWorkspaceEngine>();
        builder.Services.ConfigureHttpJsonOptions(static options =>
        {
            options.SerializerOptions.TypeInfoResolverChain.Insert(0, DevBoxWireJson.Default);
            options.SerializerOptions.TypeInfoResolverChain.Insert(0, RoslynWireJsonContext.Default);
            options.SerializerOptions.TypeInfoResolverChain.Insert(0, SandboxWireJsonContext.Default);
            options.SerializerOptions.TypeInfoResolverChain.Insert(0, SandboxHostJsonContext.Default);
        });
    }

    public static void RequireSharedSecret(IEndpointConventionBuilder builder, byte[]? expectedBytes, bool allowDevBoxHeaders)
    {
        if (expectedBytes is null || expectedBytes.Length == 0)
        {
            builder.AddEndpointFilter(static (_, _) => ValueTask.FromResult<object?>(Results.Unauthorized()));
            return;
        }

        builder.AddEndpointFilter(async (context, next) =>
            IsAuthorizedRequest(context.HttpContext, expectedBytes, allowDevBoxHeaders)
                ? await next(context).ConfigureAwait(false)
                : Results.Unauthorized());
    }

    public static void MapAppRoutes(RouteGroupBuilder apps)
    {
        apps.MapPost("/deploy", DeployAppAsync);
        apps.MapPost("/dispatch", DispatchAppAsync);
        apps.MapPost("/unload", UnloadAppAsync);
    }

    public static void RegisterStartupBanner(WebApplication app, string? normalizedUnixSocketPath)
    {
        app.Lifetime.ApplicationStarted.Register(() =>
        {
            if (!string.IsNullOrWhiteSpace(normalizedUnixSocketPath))
            {
                if (!OperatingSystem.IsWindows() && File.Exists(normalizedUnixSocketPath))
                {
                    File.SetUnixFileMode(normalizedUnixSocketPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                }

                Console.WriteLine($"SANDBOX_LISTENING={AppSandboxHost.ToUnixUri(normalizedUnixSocketPath)}");
                Console.Out.Flush();
                return;
            }

            foreach (var address in app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()?.Addresses ?? [])
            {
                Console.WriteLine($"SANDBOX_LISTENING={address}");
            }

            Console.Out.Flush();
        });
    }

    private static void PrepareSocketDirectory(string normalizedPath)
    {
        var dir = Path.GetDirectoryName(normalizedPath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            if (OperatingSystem.IsWindows())
            {
                Directory.CreateDirectory(dir);
            }
            else
            {
                Directory.CreateDirectory(dir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
        }

        if (File.Exists(normalizedPath))
        {
            File.Delete(normalizedPath);
        }
    }

    private static void ConfigureKernelHttpClient(WebApplicationBuilder builder)
    {
        var kernelUds = builder.Configuration["SANDBOX_KERNEL_UDS"] ?? Environment.GetEnvironmentVariable("SANDBOX_KERNEL_UDS");
        var kernelUrl = builder.Configuration["SANDBOX_KERNEL_URL"];
        if (string.IsNullOrWhiteSpace(kernelUds) && AppSandboxHost.TryExtractUnixSocketPath(kernelUrl, out var parsedUds))
        {
            kernelUds = parsedUds;
        }

        var http = builder.Services.AddHttpClient("SandboxKernel", client =>
        {
            if (!string.IsNullOrWhiteSpace(kernelUds))
            {
                client.BaseAddress = new Uri("http://localhost", UriKind.Absolute);
            }
            else if (!string.IsNullOrWhiteSpace(kernelUrl) && Uri.TryCreate(kernelUrl, UriKind.Absolute, out var baseUri))
            {
                client.BaseAddress = baseUri;
            }
        });

        if (!string.IsNullOrWhiteSpace(kernelUds))
        {
            var bound = Path.GetFullPath(kernelUds);
            http.ConfigurePrimaryHttpMessageHandler(() => Egress.UnixSocketHandler(bound));
        }
    }

    private static bool IsAuthorizedRequest(HttpContext http, byte[] expectedBytes, bool allowDevBoxHeaders)
    {
        if (allowDevBoxHeaders && http.Request.Headers.TryGetValue("X-DevBox-Token", out var devBox) && devBox.Count == 1)
        {
            return MatchesSecret(devBox[0], expectedBytes);
        }

        if (http.Request.Headers.TryGetValue("X-Sandbox-Enroll-Key", out var enroll) && enroll.Count == 1)
        {
            return MatchesSecret(enroll[0], expectedBytes);
        }

        if (allowDevBoxHeaders && http.Request.Headers.TryGetValue("Authorization", out var auth) && auth.Count == 1)
        {
            var raw = auth[0] ?? string.Empty;
            if (raw.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            {
                return MatchesSecret(raw["Bearer ".Length..].Trim(), expectedBytes);
            }
        }

        return false;
    }

    private static bool MatchesSecret(string? candidate, byte[] expected)
    {
        var bytes = Encoding.UTF8.GetBytes(candidate ?? string.Empty);
        return bytes.Length == expected.Length && CryptographicOperations.FixedTimeEquals(bytes, expected);
    }

    private static async Task<IResult> DeployAppAsync(DeployAppRequest request, AppSandboxHost host, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.BrainId) || string.IsNullOrWhiteSpace(request.AppKey) || string.IsNullOrWhiteSpace(request.AssemblyBase64))
        {
            return Results.Json(new SandboxErrorResponse("BrainId, AppKey, and AssemblyBase64 are required."), SandboxHostJsonContext.Default.SandboxErrorResponse, statusCode: StatusCodes.Status400BadRequest);
        }

        try
        {
            return Results.Ok(await host.DeployAsync(request, ct).ConfigureAwait(false));
        }
        catch (FileLoadException error)
        {
            return Results.Json(new SandboxDisallowedAssemblyResponse(error.Message, "DisallowedAssembly", error.FileName), SandboxHostJsonContext.Default.SandboxDisallowedAssemblyResponse, statusCode: StatusCodes.Status422UnprocessableEntity);
        }
        catch (Exception error) when (error is BadImageFormatException or InvalidOperationException or ArgumentException)
        {
            return Results.Json(new SandboxTypedErrorResponse(error.Message, error.GetType().Name), SandboxHostJsonContext.Default.SandboxTypedErrorResponse, statusCode: StatusCodes.Status400BadRequest);
        }
    }

    private static async Task<IResult> DispatchAppAsync(DispatchAppRequest request, AppSandboxHost host, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.BrainId) || string.IsNullOrWhiteSpace(request.AppKey) || string.IsNullOrWhiteSpace(request.Kind))
        {
            return Results.Json(new SandboxErrorResponse("BrainId, AppKey, and Kind are required."), SandboxHostJsonContext.Default.SandboxErrorResponse, statusCode: StatusCodes.Status400BadRequest);
        }

        try
        {
            return Results.Ok(await host.DispatchAsync(request, ct).ConfigureAwait(false));
        }
        catch (KeyNotFoundException ex)
        {
            return Results.Json(new SandboxErrorResponse(ex.Message), SandboxHostJsonContext.Default.SandboxErrorResponse, statusCode: StatusCodes.Status404NotFound);
        }
    }

    private static async Task<IResult> UnloadAppAsync(UnloadAppRequest request, AppSandboxHost host, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.BrainId) || string.IsNullOrWhiteSpace(request.AppKey))
        {
            return Results.Json(new SandboxErrorResponse("BrainId and AppKey are required."), SandboxHostJsonContext.Default.SandboxErrorResponse, statusCode: StatusCodes.Status400BadRequest);
        }

        return Results.Ok(await host.UnloadAsync(request.BrainId, request.AppKey, ct).ConfigureAwait(false));
    }
}
