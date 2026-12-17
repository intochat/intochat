using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO.Pipes;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using DigitalBrain.Capabilities.Connections.Sealing;
using DigitalBrain.Capabilities.Secrets;
using IntoChat.OS.Host.Custody.Ephemeral;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.Apps.DevBox;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.Workspace.DevBox;

internal sealed class UnixSocketOrchestratorTransport(string socketPath) : IDevContainerOrchestratorTransport
{
    private long _seq;

    public async Task<OrchestratorIpcEnvelopeResponse> CallAsync(string method, JsonElement? payload, CancellationToken ct)
    {
        using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        await socket.ConnectAsync(new UnixDomainSocketEndPoint(socketPath), ct).ConfigureAwait(false);

        using var cancelReg = ct.Register(static state =>
        {
            try { ((Socket)state!).Dispose(); } catch (ObjectDisposedException) { }
        }, socket);

        await using var stream = new NetworkStream(socket, ownsSocket: false);
        var req = new OrchestratorIpcEnvelopeRequest(method, $"ic-{Interlocked.Increment(ref _seq)}", payload);
        var reqBytes = JsonSerializer.SerializeToUtf8Bytes(req, OrchestratorIpcJsonContext.Default.OrchestratorIpcEnvelopeRequest);
        await stream.WriteAsync(reqBytes, ct).ConfigureAwait(false);
        await stream.WriteAsync("\n"u8.ToArray(), ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);

        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
        var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(line))
        {
            throw new EndOfStreamException($"Orchestrator socket '{socketPath}' closed before returning a response for '{method}'.");
        }

        return JsonSerializer.Deserialize(line, OrchestratorIpcJsonContext.Default.OrchestratorIpcEnvelopeResponse)
            ?? throw new InvalidOperationException($"Orchestrator returned null envelope for '{method}'.");
    }
}

internal sealed class NamedPipeOrchestratorTransport(string pipeName) : IDevContainerOrchestratorTransport
{
    private long _seq;

    public async Task<OrchestratorIpcEnvelopeResponse> CallAsync(string method, JsonElement? payload, CancellationToken ct)
    {
        var normalizedPipe = pipeName.StartsWith(@"\\.\pipe\", StringComparison.OrdinalIgnoreCase)
            ? pipeName[@"\\.\pipe\".Length..]
            : pipeName;
        await using var pipe = new NamedPipeClientStream(".", normalizedPipe, PipeDirection.InOut, PipeOptions.Asynchronous);
        await pipe.ConnectAsync(15_000, ct).ConfigureAwait(false);

        var req = new OrchestratorIpcEnvelopeRequest(method, $"ic-{Interlocked.Increment(ref _seq)}", payload);
        var reqBytes = JsonSerializer.SerializeToUtf8Bytes(req, OrchestratorIpcJsonContext.Default.OrchestratorIpcEnvelopeRequest);
        await pipe.WriteAsync(reqBytes, ct).ConfigureAwait(false);
        await pipe.WriteAsync("\n"u8.ToArray(), ct).ConfigureAwait(false);
        await pipe.FlushAsync(ct).ConfigureAwait(false);

        using var reader = new StreamReader(pipe, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
        var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(line))
        {
            throw new EndOfStreamException($"Named pipe '{normalizedPipe}' closed before returning '{method}'.");
        }

        return JsonSerializer.Deserialize(line, OrchestratorIpcJsonContext.Default.OrchestratorIpcEnvelopeResponse)
            ?? throw new InvalidOperationException($"Orchestrator returned null envelope for '{method}'.");
    }
}

internal sealed class TcpOrchestratorTransport(string hostAndPort) : IDevContainerOrchestratorTransport
{
    private long _seq;

    public async Task<OrchestratorIpcEnvelopeResponse> CallAsync(string method, JsonElement? payload, CancellationToken ct)
    {
        var trimmed = hostAndPort.Trim().Replace("tcp://", "", StringComparison.OrdinalIgnoreCase);
        var colon = trimmed.LastIndexOf(':');
        if (colon <= 0 || !int.TryParse(trimmed[(colon + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var port))
        {
            throw new ArgumentException($"Invalid TCP orchestrator endpoint '{hostAndPort}'.");
        }

        var host = trimmed[..colon];
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(host, port, ct).ConfigureAwait(false);

        using var cancelReg = ct.Register(static state =>
        {
            try { ((TcpClient)state!).Dispose(); } catch (ObjectDisposedException) { }
        }, tcp);

        await using var stream = tcp.GetStream();
        var req = new OrchestratorIpcEnvelopeRequest(method, $"ic-{Interlocked.Increment(ref _seq)}", payload);
        var reqBytes = JsonSerializer.SerializeToUtf8Bytes(req, OrchestratorIpcJsonContext.Default.OrchestratorIpcEnvelopeRequest);
        await stream.WriteAsync(reqBytes, ct).ConfigureAwait(false);
        await stream.WriteAsync("\n"u8.ToArray(), ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);

        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
        var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(line))
        {
            throw new EndOfStreamException($"TCP bridge '{hostAndPort}' closed before returning '{method}'.");
        }

        return JsonSerializer.Deserialize(line, OrchestratorIpcJsonContext.Default.OrchestratorIpcEnvelopeResponse)
            ?? throw new InvalidOperationException($"Orchestrator returned null envelope for '{method}'.");
    }
}

internal sealed class DockerExecOrchestratorTransport(
    string containerName,
    string socketPath,
    IProcessRunner processes) : IDevContainerOrchestratorTransport
{
    private const string StdioUnixSocketRelayScript =
        "if command -v socat >/dev/null 2>&1; then exec socat STDIO UNIX-CONNECT:\"$1\"; " +
        "elif command -v nc >/dev/null 2>&1; then exec nc -U \"$1\"; " +
        "elif command -v node >/dev/null 2>&1; then ORCH_SOCK=\"$1\" exec node -e \"const fs=require('fs'),net=require('net');const req=fs.readFileSync(0,'utf8');const s=net.connect(process.env.ORCH_SOCK,()=>s.write(req));let b='';s.setEncoding('utf8');s.on('data',c=>{b+=c;const i=b.indexOf('\\n');if(i>=0){process.stdout.write(b.slice(0,i+1),()=>process.exit(0));}});s.on('end',()=>{if(b)process.stdout.write(b);process.exit(0);});s.on('error',e=>{console.error(e.message);process.exit(1);});\"; " +
        "elif command -v python3 >/dev/null 2>&1; then exec python3 -c \"import socket,sys; s=socket.socket(socket.AF_UNIX,socket.SOCK_STREAM); s.connect(sys.argv[1]); s.sendall(sys.stdin.buffer.read()); s.shutdown(socket.SHUT_WR); print(s.makefile('rb').readline().decode(), end='')\" \"$1\"; " +
        "else echo 'No stdio UNIX socket relay (socat, nc, node, python3) found in container.' >&2; exit 127; fi";

    public async Task<OrchestratorIpcEnvelopeResponse> CallAsync(string method, JsonElement? payload, CancellationToken ct)
    {
        var args = BuildCliArguments(method, payload, out var stdinData);
        var dockerArgs = args.Count > 0 && string.Equals(args[0], "sh", StringComparison.Ordinal)
            ? new List<string> { "exec", "-i", containerName }
            : new List<string> { "exec", "-i", containerName, "devcontainer-orchestrator" };
        dockerArgs.AddRange(args);

        if (stdinData is null)
        {
            var result = await processes.RunAsync("docker", [.. dockerArgs], Directory.GetCurrentDirectory(), null, ct).ConfigureAwait(false);
            return ParseCliResponse(method, result.ExitCode, result.Output, result.Error);
        }

        var psi = new ProcessStartInfo("docker")
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (var key in psi.Environment.Keys.Where(SlotProxyAuthBridge.IsSecretEnvVariable).ToArray())
        {
            psi.Environment.Remove(key);
        }
        foreach (var a in dockerArgs)
        {
            psi.ArgumentList.Add(a);
        }

        using var proc = Process.Start(psi)
            ?? throw new InvalidOperationException("Failed to start 'docker exec -i' process for devcontainer-orchestrator.");
        await proc.StandardInput.WriteAsync(stdinData.AsMemory(), ct).ConfigureAwait(false);
        proc.StandardInput.Close();
        var stdoutTask = proc.StandardOutput.ReadToEndAsync(ct);
        var stderrTask = proc.StandardError.ReadToEndAsync(ct);
        await proc.WaitForExitAsync(ct).ConfigureAwait(false);
        return ParseCliResponse(method, proc.ExitCode, await stdoutTask.ConfigureAwait(false), await stderrTask.ConfigureAwait(false));
    }

    internal List<string> BuildCliArguments(string method, JsonElement? payload, out string? stdinData)
    {
        stdinData = null;
        var args = new List<string>();
        switch (method)
        {
            case "operator_pool":
                args.AddRange(["operator", "pool", "--socket", socketPath, "--json"]);
                if (GetString(payload, "project") is { } projFilter)
                {
                    args.AddRange(["--project", projFilter]);
                }
                break;

            case "acquire":
                args.AddRange(["acquire", "--socket", socketPath, "--holder", GetString(payload, "holder") ?? "", "--json"]);
                if (GetString(payload, "project") is { } acqProj) { args.AddRange(["--project", acqProj]); }
                if (GetBool(payload, "ephemeral")) { args.Add("--ephemeral"); }
                if (payload?.TryGetProperty("allow_hosts", out var ah) == true && ah.ValueKind == JsonValueKind.Array)
                {
                    foreach (var host in ah.EnumerateArray())
                    {
                        if (host.GetString() is { Length: > 0 } h) { args.AddRange(["--allow-host", h]); }
                    }
                }
                break;

            case "exec":
                args.AddRange(["sh", "-c", StdioUnixSocketRelayScript, "sh", socketPath]);
                stdinData = JsonSerializer.Serialize(
                    new OrchestratorIpcEnvelopeRequest("exec", Guid.NewGuid().ToString("N"), payload),
                    OrchestratorIpcJsonContext.Default.OrchestratorIpcEnvelopeRequest) + "\n";
                break;

            case "fs":
                var op = GetString(payload, "op") ?? "read";
                var target = GetString(payload, "target") ?? "@main";
                args.AddRange(["fs", op, target, "--socket", socketPath, "--stdin-json", "--json"]);
                if (GetString(payload, "project") is { } fsProj) { args.AddRange(["--project", fsProj]); }
                stdinData = payload?.GetRawText() ?? "{}";
                break;

            case "park":
                args.AddRange(["park", GetString(payload, "slot_id") ?? "", "--socket", socketPath, "--holder", GetString(payload, "holder") ?? "", "--json"]);
                break;

            case "resume":
                args.AddRange(["resume", GetString(payload, "target") ?? "", "--socket", socketPath, "--holder", GetString(payload, "holder") ?? "", "--json"]);
                break;

            case "release":
                args.AddRange(["release", GetString(payload, "slot_id") ?? "", "--socket", socketPath, "--holder", GetString(payload, "holder") ?? "", "--json"]);
                if (GetBool(payload, "discard")) { args.Add("--discard"); }
                break;

            case "auth_unlock":
                args.AddRange(["auth-unlock", "--socket", socketPath, "--kind", GetString(payload, "kind") ?? "forge", "--json"]);
                if (GetString(payload, "key") is { } key) { args.AddRange(["--key", key]); }
                else if (GetString(payload, "project") is { } authProj) { args.AddRange(["--project", authProj]); }
                stdinData = (GetString(payload, "token") ?? "") + "\n";
                break;

            default:
                throw new NotSupportedException($"CLI bridge does not support method '{method}'.");
        }

        return args;
    }

    private static OrchestratorIpcEnvelopeResponse ParseCliResponse(string method, int exitCode, string stdout, string stderr)
    {
        if (exitCode == 0 && !string.IsNullOrWhiteSpace(stdout))
        {
            using var doc = JsonDocument.Parse(stdout);
            if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("ok", out _))
            {
                return JsonSerializer.Deserialize(stdout, OrchestratorIpcJsonContext.Default.OrchestratorIpcEnvelopeResponse)
                    ?? new OrchestratorIpcEnvelopeResponse(false, null, new OrchestratorIpcError("ERR_DECODE", "Empty NDJSON response."), null);
            }

            return new OrchestratorIpcEnvelopeResponse(true, null, null, doc.RootElement.Clone());
        }

        if (method == "exec" && !string.IsNullOrWhiteSpace(stdout))
        {
            try
            {
                using var doc = JsonDocument.Parse(stdout);
                if (doc.RootElement.TryGetProperty("exit_code", out _))
                {
                    return new OrchestratorIpcEnvelopeResponse(true, null, null, doc.RootElement.Clone());
                }
            }
            catch (JsonException)
            {
            }
        }

        var msg = string.IsNullOrWhiteSpace(stderr) ? stdout : stderr;
        return new OrchestratorIpcEnvelopeResponse(
            Ok: false,
            RequestId: null,
            Error: new OrchestratorIpcError("ERR_INTERNAL", msg.Trim()),
            Payload: null);
    }

    private static string? GetString(JsonElement? payload, string name)
        => payload is { ValueKind: JsonValueKind.Object } obj && obj.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString()
            : null;

    private static bool GetBool(JsonElement? payload, string name)
        => payload is { ValueKind: JsonValueKind.Object } obj
            && obj.TryGetProperty(name, out var prop)
            && prop.ValueKind == JsonValueKind.True;
}
