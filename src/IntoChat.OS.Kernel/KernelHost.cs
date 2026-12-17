using System.Net;
using System.Reflection;
using DigitalBrain.Capabilities.Mesh;
using DigitalBrain.Modules.Configuration;
using DigitalBrain.Runtime.Http.Mesh;
using IntoChat.Mesh;
using IntoChat.Mesh.Domain;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Http;
using IntoChat.OS.Kernel.AspireServer;
using IntoChat.OS.Kernel.DevUI;
using IntoChat.OS.Kernel.Http;
using IntoChat.OS.Kernel.Infra;
using IntoChat.OS.Kernel.Mcp;
using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.Server.Kestrel.Core;

namespace IntoChat.OS.Kernel;

/// <summary>
/// Composable WebApplicationBuilder and WebApplication extensions for an IntoChat OS Kernel host process.
/// </summary>
public static class KernelHost
{
    public static WebApplicationBuilder AddIntoChatOSKernel(
        this WebApplicationBuilder builder,
        Assembly? rootAssembly = null,
        Action<IntoChatOSServerBuilder, IConfiguration>? configureServer = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
#if !INTOCHAT_OS_AOT
        if (OpenApiContract.IsGenerating) { OpenApiContract.ApplyBuildDefaults(builder.Configuration); }
#endif
        LocalRunDefaults.Apply(builder.Configuration);
        var topology = builder.Configuration[IntoChatOSNames.TopologyKey];
        ConfigureSovereignUnixSocketKestrel(builder, topology);
        ConfigureMeshMtlsKestrelIfEnabled(builder);
        // The contract carries the Windows edge on every build machine, so the generated document is the same everywhere.
        var catalog = (OperatingSystem.IsWindows() || OpenApiContract.IsGenerating
                ? OperatingSystemModules.WithWindowsEdge(rootAssembly)
                : OperatingSystemModules.Discover(rootAssembly))
            .Where(module => module.LoadsUnder(topology))
            .ToArray();
        var explicitDashboard = builder.Configuration.GetValue<bool?>("OrleansDashboard:Enabled")
            ?? builder.Configuration.GetValue<bool?>("IntoChatOS:OrleansDashboard:Enabled");
        var dashboardEnabled = explicitDashboard
            ?? (string.Equals(IntoChatOSNames.CanonicalTopology(topology), IntoChatOSNames.TopologyLocal, StringComparison.Ordinal)
                || (builder.Environment.IsDevelopment() && !string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"])));
        builder.AddIntoChatOSServer(server =>
        {
#if !INTOCHAT_OS_AOT
            if (dashboardEnabled) { server.UseOrleansDashboard(); }
#else
            _ = dashboardEnabled;
#endif
            server.AddOperatingSystem(catalog);
            configureServer?.Invoke(server, builder.Configuration);
        });
        builder.Services.AddSingleton<LocalSqliteInfraProvider>();
        if (IntoChatOSNames.IsSovereignTopology(topology))
        {
            builder.Services.AddSingleton<SovereignNativeInfraProvider>();
        }
        else
        {
            builder.Services.AddSingleton<DockerInfraProvider>();
            builder.Services.AddSingleton<AspireInfraProvider>();
        }
        builder.Services.AddIntoChatOSMcp(builder.Configuration);
        builder.AddDevUIForIno();
#if !INTOCHAT_OS_AOT
        if (OpenApiContract.IsGenerating) { builder.Services.AddOpenApiContract(); }
#endif
        return builder;
    }

    public static WebApplication MapIntoChatOSKernel(
        this WebApplication app,
        Action<WebApplication>? beforeAccountSession = null,
        Action<WebApplication>? configureApp = null)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.MapIntoChatOSServer(beforeAccountSession);
        app.MapIntoChatOSMcp();
        app.MapDevUIForIno();
        configureApp?.Invoke(app);
        return app;
    }

    public static async Task<int> RunIntoChatOSKernelAsync(
        this WebApplication app,
        string[] args,
        Assembly? rootAssembly = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(args);
        _ = rootAssembly;

        await app.RunAsync(cancellationToken);
        return Environment.ExitCode;
    }

    public static async Task<int> RunAsync(
        string[] args,
        Assembly? rootAssembly = null,
        Action<IntoChatOSServerBuilder, IConfiguration>? configureServer = null,
        Action<WebApplication>? beforeAccountSession = null,
        Action<WebApplication>? configureApp = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(args);

        var builder = WebApplication.CreateBuilder(args);
        builder.AddIntoChatOSKernel(rootAssembly, configureServer);
        var app = builder.Build();
        app.MapIntoChatOSKernel(beforeAccountSession, configureApp);
        return await app.RunIntoChatOSKernelAsync(args, rootAssembly, cancellationToken);
    }

    public static void ConfigureSovereignUnixSocketKestrel(WebApplicationBuilder builder, string? topology = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var effectiveTopology = topology ?? builder.Configuration[IntoChatOSNames.TopologyKey];
        var configuredSocketPath = builder.Configuration[IntoChatOSNames.SocketPathKey];
        if (string.IsNullOrWhiteSpace(configuredSocketPath) && IntoChatOSNames.IsSovereignTopology(effectiveTopology))
        {
            configuredSocketPath = IntoChatOSNames.DefaultSovereignSocketPath;
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                [IntoChatOSNames.SocketPathKey] = configuredSocketPath,
            });
        }

        if (string.IsNullOrWhiteSpace(configuredSocketPath))
        {
            return;
        }

        var preparedSocketPath = UnixSocketEndpointPreparer.PrepareDirectoryAndCleanStaleSocket(configuredSocketPath);
        if (IntoChatOSNames.IsSovereignTopology(effectiveTopology)
            && string.IsNullOrWhiteSpace(builder.Configuration[IntoChatOSNames.BindKey]))
        {
            // Zero-TCP Owner UI surface on bare-metal Sovereign OS: clear default http://localhost:5000 fallback.
            builder.WebHost.UseUrls();
        }

        var allowedUids = ParseAllowedUnixUserIds(builder.Configuration["IntoChatOS:Security:AllowedShellUids"]);
        var nativeGrpcSocketPath = ResolveNativeGrpcUnixSocketPath(builder, effectiveTopology, preparedSocketPath);
        var sandboxEdgeSocketPath = ResolveSandboxEdgeUnixSocketPath(builder, effectiveTopology, preparedSocketPath);
        if (!string.IsNullOrWhiteSpace(sandboxEdgeSocketPath))
        {
            builder.Services.AddSingleton(new IntoChat.OS.Kernel.Sandbox.SandboxEdgeUnixSocketHost(sandboxEdgeSocketPath));
        }

        builder.WebHost.ConfigureKestrel(kestrel =>
        {
            // Owner HTTP/1.1 + gRPC-Web + WebSockets UDS (neurons.sock): supports REST, /ai/talk duplex WebSockets, and gRPC-Web without TLS.
            kestrel.ListenUnixSocket(preparedSocketPath, listen =>
            {
                listen.Protocols = HttpProtocols.Http1AndHttp2;
                listen.UseUnixPeerCredentialAttestation(allowedUids);
            });

            // Dedicated HTTP/2 cleartext (h2c prior-knowledge) UDS (neurons.h2c.sock) for native C++20 DRM embedder / GrpcChannel HTTP/2 streams.
            if (!string.IsNullOrWhiteSpace(nativeGrpcSocketPath))
            {
                kestrel.ListenUnixSocket(nativeGrpcSocketPath, listen =>
                {
                    listen.Protocols = HttpProtocols.Http2;
                    listen.UseUnixPeerCredentialAttestation(allowedUids);
                });
            }

            if (!string.IsNullOrWhiteSpace(sandboxEdgeSocketPath))
            {
                kestrel.ListenUnixSocket(sandboxEdgeSocketPath, listen =>
                {
                    listen.Protocols = HttpProtocols.Http1AndHttp2;
                    IntoChat.OS.Kernel.Sandbox.SandboxEdgeUnixSocketHost.MarkSandboxEdgeConnection(listen);
                });
            }
        });
    }

    public static string DeriveNativeGrpcSocketPath(string ownerSocketPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerSocketPath);
        var full = Path.GetFullPath(ownerSocketPath);
        var dir = Path.GetDirectoryName(full) ?? "/run/intochat";
        var name = Path.GetFileNameWithoutExtension(full);
        var ext = Path.GetExtension(full);
        return Path.Combine(dir, string.IsNullOrEmpty(ext) ? $"{name}.h2c" : $"{name}.h2c{ext}");
    }

    private static string? ResolveNativeGrpcUnixSocketPath(WebApplicationBuilder builder, string? effectiveTopology, string ownerSocketPath)
    {
        var explicitGrpc = builder.Configuration["IntoChatOS:GrpcSocketPath"];
        if (!string.IsNullOrWhiteSpace(explicitGrpc))
        {
            return UnixSocketEndpointPreparer.PrepareDirectoryAndCleanStaleSocket(explicitGrpc);
        }

        if (IntoChatOSNames.IsSovereignTopology(effectiveTopology))
        {
            return UnixSocketEndpointPreparer.PrepareDirectoryAndCleanStaleSocket(DeriveNativeGrpcSocketPath(ownerSocketPath));
        }

        return null;
    }

    public static string? ConfigureSandboxEdgeUnixSocketKestrel(
        WebApplicationBuilder builder,
        string? explicitEdgeSocketPath = null,
        bool deleteParentDirectoryOnDispose = false)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var path = explicitEdgeSocketPath
            ?? builder.Configuration[$"{DigitalBrain.Modules.Configuration.ModuleConfiguration.ModuleOptionsSection(IntoChat.OS.Kernel.Sandbox.SandboxOptions.SectionName)}:EdgeUnixSocketPath"];
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var prepared = UnixSocketEndpointPreparer.PrepareDirectoryAndCleanStaleSocket(path);
        builder.Services.AddSingleton(new IntoChat.OS.Kernel.Sandbox.SandboxEdgeUnixSocketHost(prepared, deleteParentDirectoryOnDispose));
        builder.WebHost.ConfigureKestrel(kestrel =>
        {
            kestrel.ListenUnixSocket(prepared, listen =>
            {
                listen.Protocols = HttpProtocols.Http1AndHttp2;
                IntoChat.OS.Kernel.Sandbox.SandboxEdgeUnixSocketHost.MarkSandboxEdgeConnection(listen);
            });
        });
        return prepared;
    }

    private static string? ResolveSandboxEdgeUnixSocketPath(WebApplicationBuilder builder, string? effectiveTopology, string ownerSocketPath)
    {
        var sandboxSection = DigitalBrain.Modules.Configuration.ModuleConfiguration.ModuleOptionsSection(IntoChat.OS.Kernel.Sandbox.SandboxOptions.SectionName);
        var explicitEdge = builder.Configuration[$"{sandboxSection}:EdgeUnixSocketPath"];
        if (!string.IsNullOrWhiteSpace(explicitEdge))
        {
            return UnixSocketEndpointPreparer.PrepareDirectoryAndCleanStaleSocket(explicitEdge);
        }

        if (!OperatingSystem.IsWindows() && IntoChatOSNames.IsSovereignTopology(effectiveTopology))
        {
            var parent = Path.GetDirectoryName(ownerSocketPath) ?? "/run/intochat";
            var autoEdgePath = Path.Combine(parent, "sandbox-edge", "edge.sock");
            return UnixSocketEndpointPreparer.PrepareDirectoryAndCleanStaleSocket(autoEdgePath);
        }

        return null;
    }

    private static uint[]? ParseAllowedUnixUserIds(string? rawCsv)
    {
        if (string.IsNullOrWhiteSpace(rawCsv))
        {
            return null;
        }

        var uids = new List<uint>();
        foreach (var token in rawCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!uint.TryParse(token, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var uid))
            {
                throw new InvalidOperationException($"Invalid UID '{token}' in IntoChatOS:Security:AllowedShellUids.");
            }

            uids.Add(uid);
        }

        return [.. uids];
    }

    public static void ConfigureMeshMtlsKestrelIfEnabled(WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
#if !INTOCHAT_OS_AOT
        if (OpenApiContract.IsGenerating)
        {
            return;
        }
#endif
        var section = builder.Configuration.GetSection(ModuleConfiguration.ModuleOptionsSection(MeshModule.ManifestName));
        var rawEnabled = section["Enabled"];
        var meshOpts = section.Get<MeshOptions>();
        if (rawEnabled is null)
        {
            meshOpts = MeshOptions.ResolveDesktopAware(meshOpts, builder.Configuration[IntoChatOSNames.TopologyKey]);
        }

        if (meshOpts is not { Enabled: true })
        {
            return;
        }

        meshOpts.Validate();
        IPAddress bindIp = !string.IsNullOrWhiteSpace(meshOpts.BindAddress)
            ? IPAddress.Parse(meshOpts.BindAddress.Trim())
            : IPAddress.Loopback;

        builder.WebHost.ConfigureKestrel((context, kestrel) =>
        {
            var sp = kestrel.ApplicationServices;
            var trust = sp.GetRequiredService<DynamicMeshTrustStore>();
            var validator = sp.GetRequiredService<PinnedPeerCertificateValidator>();
            kestrel.ConfigureMeshMtlsEndpoint(
                meshOpts.MeshPort,
                trust.EnsureLocalCertificate,
                validator,
                bindIp,
                meshOpts.Tls13Only);

            // Preserve primary HTTP/HTTPS urls (--urls / ASPNETCORE_URLS) alongside the dedicated :7443 Mesh mTLS listener!
            var configuredUrls = context.Configuration["urls"]
                ?? context.Configuration["ASPNETCORE_URLS"];
            if (!string.IsNullOrWhiteSpace(configuredUrls))
            {
                foreach (var rawUrl in configuredUrls.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (Uri.TryCreate(rawUrl, UriKind.Absolute, out var uri)
                        && string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
                        && uri.Port != meshOpts.MeshPort)
                    {
                        var hostIp = string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase)
                            ? IPAddress.Loopback
                            : IPAddress.TryParse(uri.Host, out var parsedHost) ? parsedHost : IPAddress.Any;
                        kestrel.Listen(hostIp, uri.Port);
                    }
                }
            }
        });
    }
}
