using System.IO.Pipes;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using IntoChat.Modules.Apps;

namespace IntoChat.Modules.Workspace.DevBox;

internal static class StreamLineJsonRpcTransport
{
    public static async Task<OrchestratorIpcEnvelopeResponse> CallStreamAsync(
        Stream stream, string method, JsonElement? payload, CancellationToken ct)
    {
        var req = new OrchestratorIpcEnvelopeRequest(method, $"ic-{Guid.NewGuid():N}"[..16], payload);
        var reqBytes = JsonSerializer.SerializeToUtf8Bytes(req, DevContainersJsonContext.Default.OrchestratorIpcEnvelopeRequest);
        var frame = new byte[reqBytes.Length + 1];
        reqBytes.CopyTo(frame, 0);
        frame[^1] = (byte)'\n';
        await stream.WriteAsync(frame, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);

        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
        var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(line))
        {
            throw new IOException("Orchestrator IPC returned an empty response.");
        }
        return JsonSerializer.Deserialize(line, DevContainersJsonContext.Default.OrchestratorIpcEnvelopeResponse)
            ?? throw new IOException("Failed to deserialize orchestrator IPC response.");
    }
}

internal sealed class UnixSocketOrchestratorTransport(string socketPath) : IDevContainerOrchestratorTransport
{
    public async Task<OrchestratorIpcEnvelopeResponse> CallAsync(string method, JsonElement? payload, CancellationToken ct)
    {
        using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        await socket.ConnectAsync(new UnixDomainSocketEndPoint(socketPath), ct).ConfigureAwait(false);
        using var stream = new NetworkStream(socket, ownsSocket: false);
        return await StreamLineJsonRpcTransport.CallStreamAsync(stream, method, payload, ct).ConfigureAwait(false);
    }
}

internal sealed class NamedPipeOrchestratorTransport(string pipeName) : IDevContainerOrchestratorTransport
{
    public async Task<OrchestratorIpcEnvelopeResponse> CallAsync(string method, JsonElement? payload, CancellationToken ct)
    {
        using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        await pipe.ConnectAsync(15_000, ct).ConfigureAwait(false);
        return await StreamLineJsonRpcTransport.CallStreamAsync(pipe, method, payload, ct).ConfigureAwait(false);
    }
}

internal sealed class TcpOrchestratorTransport(string hostAndPort) : IDevContainerOrchestratorTransport
{
    public async Task<OrchestratorIpcEnvelopeResponse> CallAsync(string method, JsonElement? payload, CancellationToken ct)
    {
        var colon = hostAndPort.LastIndexOf(':');
        if (colon <= 0 || !int.TryParse(hostAndPort[(colon + 1)..], out var port))
        {
            throw new ArgumentException($"Invalid orchestrator TCP endpoint: '{hostAndPort}'.");
        }
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(hostAndPort[..colon], port, ct).ConfigureAwait(false);
        using var stream = tcp.GetStream();
        return await StreamLineJsonRpcTransport.CallStreamAsync(stream, method, payload, ct).ConfigureAwait(false);
    }
}
