using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DigitalBrain.Modules.Configuration;
using IntoChat.OS.Kernel.Mcp;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Orleans.Configuration;

namespace IntoChat.OS.Kernel.Platform;

public static class SiloDiagnostics
{
    public static string KeyConfiguration => ModuleConfiguration.DiagnosticsKey;
    public const string KeyHeader = "X-IntoChatOS-Diagnostics";
    public const string RevisionVariable = "CONTAINER_APP_REVISION";
    public const string SiloPath = "/_diagnostics/silo";
    public const string CanaryPath = "/_diagnostics/canary";
    public const int MaxCanaryLength = 256;
    private const string CanaryDirectory = "diagnostics";
    private const string CanaryFile = "canary.json";
    private static readonly SemaphoreSlim CanaryWrites = new(1, 1);

    public static IServiceCollection AddSiloDiagnostics(this IServiceCollection services)
    {
        _ = services.AddMetrics();
        services.TryAddSingleton(TimeProvider.System);
        return services;
    }

    public static IEndpointRouteBuilder MapSiloDiagnostics(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        var configuration = endpoints.ServiceProvider.GetRequiredService<IConfiguration>();
        if (configuration[KeyConfiguration] is not { } key || string.IsNullOrWhiteSpace(key))
        {
            return endpoints;
        }

        var expected = SHA256.HashData(Encoding.UTF8.GetBytes(key));
        var group = endpoints.MapGroup("/_diagnostics")
            .AddEndpointFilter((context, next) => FilterDiagnosticsKeyAsync(context, next, expected))
            .AllowAnonymous();

        _ = group.MapGet("/silo", (IServiceProvider provider) => Results.Ok(Report(provider, configuration)));
        _ = group.MapGet("/canary", ReadCanaryAsync);
        _ = group.MapPost("/canary", (CanaryWrite write, IOptions<OsBrainStoreOptions> store, HttpContext http, CancellationToken ct) =>
            WriteCanaryAsync(write, store, http, configuration, ct));
        return endpoints;
    }

    private static async ValueTask<object?> FilterDiagnosticsKeyAsync(
        EndpointFilterInvocationContext context,
        EndpointFilterDelegate next,
        byte[] expected)
    {
        var supplied = context.HttpContext.Request.Headers[KeyHeader];
        if (supplied.Count != 1 || !CryptographicOperations.FixedTimeEquals(expected, SHA256.HashData(Encoding.UTF8.GetBytes(supplied[0] ?? string.Empty))))
        {
            return Results.Unauthorized();
        }

        context.HttpContext.Response.Headers.CacheControl = "no-store";
        return await next(context);
    }

    private static async Task<IResult> ReadCanaryAsync(IOptions<OsBrainStoreOptions> store, CancellationToken ct)
    {
        var path = CanaryPathOf(store.Value);
        if (!File.Exists(path)) { return Results.NotFound(); }
        await using var stream = File.OpenRead(path);
        return Results.Ok(await JsonSerializer.DeserializeAsync(stream, KernelMcpJsonContext.Default.CanaryRecord, ct));
    }

    private static async Task<IResult> WriteCanaryAsync(
        CanaryWrite write,
        IOptions<OsBrainStoreOptions> store,
        HttpContext http,
        IConfiguration configuration,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(write.Value) || write.Value.Length > MaxCanaryLength) { return Results.BadRequest(); }
        var clock = http.RequestServices.GetService<TimeProvider>() ?? TimeProvider.System;
        var record = new CanaryRecord(write.Value, clock.GetUtcNow(), Revision(configuration), Environment.MachineName);
        var path = CanaryPathOf(store.Value);
        _ = Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await PersistCanaryAtomicallyAsync(path, record, ct);
        return Results.Ok(record);
    }

    private static async Task PersistCanaryAtomicallyAsync(string path, CanaryRecord record, CancellationToken ct)
    {
        var staging = $"{path}.{Guid.NewGuid():N}.tmp";
        await CanaryWrites.WaitAsync(ct);
        try
        {
            await using (var stream = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                await JsonSerializer.SerializeAsync(stream, record, KernelMcpJsonContext.Default.CanaryRecord, ct);
                stream.Flush(flushToDisk: true);
            }

            File.Move(staging, path, overwrite: true);
        }
        finally
        {
            _ = CanaryWrites.Release();
            if (File.Exists(staging)) { File.Delete(staging); }
        }
    }

    private static SiloReport Report(IServiceProvider provider, IConfiguration configuration)
    {
        _ = provider.GetRequiredService<IOptions<OsBrainStoreOptions>>().Value;
        var timings = provider.GetService<StartupPhaseTimings>()?.CaptureSnapshot();
        return new SiloReport(
            provider.GetService<ILocalSiloDetails>()?.SiloAddress.ToString(),
            provider.GetService<IOptions<ClusterOptions>>()?.Value.ClusterId,
            Revision(configuration),
            Environment.MachineName,
            new SiloStorage("local", "Json"),
            System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported,
            timings);
    }

    private static string? Revision(IConfiguration configuration) => configuration[RevisionVariable] is { Length: > 0 } revision ? revision : null;

    private static string CanaryPathOf(OsBrainStoreOptions store) => Path.Combine(store.Directory, CanaryDirectory, CanaryFile);
}

public sealed record SiloReport(
    string? SiloAddress,
    string? ClusterId,
    string? Revision,
    string Hostname,
    SiloStorage Storage,
    bool IsDynamicCodeSupported = true,
    StartupPhaseTimingSnapshot? StartupTimings = null);

public sealed record SiloStorage(string Mode, string WriteFormat);

public sealed record CanaryWrite(string? Value);

public sealed record CanaryRecord(string Value, DateTimeOffset WrittenAt, string? Revision, string Hostname);
