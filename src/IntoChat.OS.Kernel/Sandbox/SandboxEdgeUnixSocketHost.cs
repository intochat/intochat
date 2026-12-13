using IntoChat.OS.Host.Http;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.Http;

namespace IntoChat.OS.Kernel.Sandbox;

internal interface ISandboxEdgeSocketFeature
{
    bool IsSandboxEdgeSocket { get; }
}

internal sealed class SandboxEdgeSocketFeature : ISandboxEdgeSocketFeature
{
    public static readonly SandboxEdgeSocketFeature Instance = new();
    public bool IsSandboxEdgeSocket => true;
}

/// <summary>
/// Tracks and enforces route isolation for the dedicated Sandbox callback Unix Domain Socket (<c>edge.sock</c>).
/// Any HTTP or gRPC request arriving on <c>edge.sock</c> outside <c>/edge/sandbox/invoke</c>, <c>/edge/sandbox/signals</c>,
/// or <c>/edge/sandbox/logs</c> is immediately rejected with HTTP 404 before reaching Owner UI or Brain endpoints.
/// </summary>
internal sealed class SandboxEdgeUnixSocketHost(string? edgeSocketPath, bool deleteParentDirectoryOnDispose = false) : IDisposable
{
    private static readonly string[] AllowedEdgePaths =
    [
        "/edge/sandbox/invoke",
        "/edge/sandbox/signals",
        "/edge/sandbox/logs",
    ];

    public string? EdgeSocketPath { get; } = string.IsNullOrWhiteSpace(edgeSocketPath) ? null : Path.GetFullPath(edgeSocketPath);

    public string? ActiveUnixCallbackUri => EdgeSocketPath is null ? null : UnixSocketReadinessProbe.ToUnixUri(EdgeSocketPath);

    public static bool IsPermittedSandboxEdgePath(PathString path)
    {
        if (!path.HasValue)
        {
            return false;
        }

        foreach (var allowed in AllowedEdgePaths)
        {
            if (path.Equals(allowed, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public static void MarkSandboxEdgeConnection(IConnectionBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Use(next => connection =>
        {
            connection.Features.Set<ISandboxEdgeSocketFeature>(SandboxEdgeSocketFeature.Instance);
            return next(connection);
        });
    }

    public static void UseSandboxEdgeSocketRouteIsolation(IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.Use(static (context, next) =>
        {
            if (context.Features.Get<ISandboxEdgeSocketFeature>() is { IsSandboxEdgeSocket: true }
                && !IsPermittedSandboxEdgePath(context.Request.Path))
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return Task.CompletedTask;
            }

            return next(context);
        });
    }

    public void Dispose()
    {
        if (!string.IsNullOrWhiteSpace(EdgeSocketPath))
        {
            try
            {
                if (File.Exists(EdgeSocketPath))
                {
                    File.Delete(EdgeSocketPath);
                }

                if (deleteParentDirectoryOnDispose
                    && Path.GetDirectoryName(EdgeSocketPath) is { Length: > 0 } parentDir
                    && Directory.Exists(parentDir))
                {
                    Directory.Delete(parentDir, recursive: true);
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
