using System.Globalization;
using DigitalBrain.Modules.Configuration;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Http;
using IntoChat.OS.Kernel.Sandbox;
using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.Server.Kestrel.Core;

namespace IntoChat.OS.Kernel;

internal static partial class KernelKestrelBinding
{
    public static void ConfigureSovereignUnixSocketKestrel(WebApplicationBuilder builder, string? topology = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var effectiveTopology = topology ?? builder.Configuration[IntoChatOSNames.TopologyKey];
        var configuredSocketPath = ResolveOwnerSocketPath(builder, effectiveTopology);
        if (string.IsNullOrWhiteSpace(configuredSocketPath))
        {
            return;
        }

        var preparedSocketPath = UnixSocketEndpointPreparer.PrepareDirectoryAndCleanStaleSocket(configuredSocketPath);
        if (IntoChatOSNames.IsSovereignTopology(effectiveTopology)
            && string.IsNullOrWhiteSpace(builder.Configuration[IntoChatOSNames.BindKey]))
        {
            _ = builder.WebHost.UseUrls();
        }

        var allowedUids = ParseAllowedUnixUserIds(builder.Configuration["IntoChatOS:Security:AllowedShellUids"]);
        var nativeGrpcSocketPath = ResolveNativeGrpcUnixSocketPath(builder, effectiveTopology, preparedSocketPath);
        var sandboxEdgeSocketPath = ResolveSandboxEdgeUnixSocketPath(builder, effectiveTopology, preparedSocketPath);
        if (!string.IsNullOrWhiteSpace(sandboxEdgeSocketPath))
        {
            _ = builder.Services.AddSingleton(new SandboxEdgeUnixSocketHost(sandboxEdgeSocketPath));
        }

        ListenSovereignUnixSockets(builder, preparedSocketPath, nativeGrpcSocketPath, sandboxEdgeSocketPath, allowedUids);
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

    public static string? ConfigureSandboxEdgeUnixSocketKestrel(
        WebApplicationBuilder builder, string? explicitEdgeSocketPath = null, bool deleteParentDirectoryOnDispose = false)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var path = explicitEdgeSocketPath
            ?? builder.Configuration[$"{ModuleConfiguration.ModuleOptionsSection(SandboxOptions.SectionName)}:EdgeUnixSocketPath"];
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var prepared = UnixSocketEndpointPreparer.PrepareDirectoryAndCleanStaleSocket(path);
        _ = builder.Services.AddSingleton(new SandboxEdgeUnixSocketHost(prepared, deleteParentDirectoryOnDispose));
        _ = builder.WebHost.ConfigureKestrel(kestrel => ListenSandboxEdgeSocket(kestrel, prepared));
        return prepared;
    }

    private static string? ResolveOwnerSocketPath(WebApplicationBuilder builder, string? effectiveTopology)
    {
        var configured = builder.Configuration[IntoChatOSNames.SocketPathKey];
        if (!string.IsNullOrWhiteSpace(configured) || !IntoChatOSNames.IsSovereignTopology(effectiveTopology))
        {
            return configured;
        }

        configured = IntoChatOSNames.DefaultSovereignSocketPath;
        _ = builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { [IntoChatOSNames.SocketPathKey] = configured });
        return configured;
    }

    private static void ListenSovereignUnixSockets(
        WebApplicationBuilder builder, string preparedSocketPath, string? nativeGrpcSocketPath, string? sandboxEdgeSocketPath, uint[]? allowedUids)
        => _ = builder.WebHost.ConfigureKestrel(kestrel =>
        {
            kestrel.ListenUnixSocket(preparedSocketPath, listen =>
            {
                listen.Protocols = HttpProtocols.Http1AndHttp2;
                listen.UseUnixPeerCredentialAttestation(allowedUids);
            });
            if (!string.IsNullOrWhiteSpace(nativeGrpcSocketPath))
            {
                kestrel.ListenUnixSocket(nativeGrpcSocketPath, listen => { listen.Protocols = HttpProtocols.Http2; listen.UseUnixPeerCredentialAttestation(allowedUids); });
            }

            if (!string.IsNullOrWhiteSpace(sandboxEdgeSocketPath))
            {
                ListenSandboxEdgeSocket(kestrel, sandboxEdgeSocketPath);
            }
        });

    private static void ListenSandboxEdgeSocket(KestrelServerOptions kestrel, string socketPath)
        => kestrel.ListenUnixSocket(socketPath, static listen =>
        {
            listen.Protocols = HttpProtocols.Http1AndHttp2;
            SandboxEdgeUnixSocketHost.MarkSandboxEdgeConnection(listen);
        });

    private static string? ResolveNativeGrpcUnixSocketPath(WebApplicationBuilder builder, string? effectiveTopology, string ownerSocketPath)
    {
        var explicitGrpc = builder.Configuration["IntoChatOS:GrpcSocketPath"];
        if (!string.IsNullOrWhiteSpace(explicitGrpc))
        {
            return UnixSocketEndpointPreparer.PrepareDirectoryAndCleanStaleSocket(explicitGrpc);
        }

        return IntoChatOSNames.IsSovereignTopology(effectiveTopology)
            ? UnixSocketEndpointPreparer.PrepareDirectoryAndCleanStaleSocket(DeriveNativeGrpcSocketPath(ownerSocketPath))
            : null;
    }

    private static string? ResolveSandboxEdgeUnixSocketPath(WebApplicationBuilder builder, string? effectiveTopology, string ownerSocketPath)
    {
        var sandboxSection = ModuleConfiguration.ModuleOptionsSection(SandboxOptions.SectionName);
        var explicitEdge = builder.Configuration[$"{sandboxSection}:EdgeUnixSocketPath"];
        if (!string.IsNullOrWhiteSpace(explicitEdge))
        {
            return UnixSocketEndpointPreparer.PrepareDirectoryAndCleanStaleSocket(explicitEdge);
        }

        if (!OperatingSystem.IsWindows() && IntoChatOSNames.IsSovereignTopology(effectiveTopology))
        {
            var parent = Path.GetDirectoryName(ownerSocketPath) ?? "/run/intochat";
            return UnixSocketEndpointPreparer.PrepareDirectoryAndCleanStaleSocket(Path.Combine(parent, "sandbox-edge", "edge.sock"));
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
            if (!uint.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out var uid))
            {
                throw new InvalidOperationException($"Invalid UID '{token}' in IntoChatOS:Security:AllowedShellUids.");
            }

            uids.Add(uid);
        }

        return [.. uids];
    }
}
