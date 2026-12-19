using System.Diagnostics;
using System.IO.Pipes;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.Apps;

namespace IntoChat.OS.Modules.Workspace.DevBox;

internal static class StreamLineJsonRpcTransport
{
    public static async Task<OrchestratorIpcEnvelopeResponse> CallStreamAsync(
        Stream stream, string method, JsonElement? payload, CancellationToken ct)
    {
        var req = new OrchestratorIpcEnvelopeRequest(method, $"ic-{Guid.NewGuid():N}"[..16], payload);
        var reqBytes = JsonSerializer.SerializeToUtf8Bytes(req, WorkspaceJsonContext.Default.OrchestratorIpcEnvelopeRequest);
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
        return JsonSerializer.Deserialize(line, WorkspaceJsonContext.Default.OrchestratorIpcEnvelopeResponse)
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
        return await RunWithStdinAsync(method, dockerArgs, stdinData, ct).ConfigureAwait(false);
    }

    private static async Task<OrchestratorIpcEnvelopeResponse> RunWithStdinAsync(
        string method, List<string> dockerArgs, string stdinData, CancellationToken ct)
    {
        var psi = new ProcessStartInfo("docker")
        {
            UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true,
        };
        foreach (var key in psi.Environment.Keys.Where(SlotProxyAuthBridge.IsSecretEnvVariable).ToArray()) { psi.Environment.Remove(key); }
        foreach (var a in dockerArgs) { psi.ArgumentList.Add(a); }

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start 'docker exec -i' process for devcontainer-orchestrator.");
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
        return method switch
        {
            "operator_pool" => BuildOperatorPoolArgs(payload),
            "acquire" => BuildAcquireArgs(payload),
            "exec" => BuildExecArgs(payload, out stdinData),
            "fs" => BuildFsArgs(payload, out stdinData),
            "park" => ["park", GetString(payload, "slot_id") ?? string.Empty, "--socket", socketPath, "--holder", GetString(payload, "holder") ?? string.Empty, "--json"],
            "resume" => ["resume", GetString(payload, "target") ?? string.Empty, "--socket", socketPath, "--holder", GetString(payload, "holder") ?? string.Empty, "--json"],
            "release" => BuildReleaseArgs(payload),
            "auth_unlock" => BuildAuthUnlockArgs(payload, out stdinData),
            _ => throw new NotSupportedException($"CLI bridge does not support method '{method}'."),
        };
    }

    private List<string> BuildOperatorPoolArgs(JsonElement? payload)
    {
        List<string> args = ["operator", "pool", "--socket", socketPath, "--json"];
        if (GetString(payload, "project") is { } proj) { args.AddRange(["--project", proj]); }
        return args;
    }

    private List<string> BuildAcquireArgs(JsonElement? payload)
    {
        List<string> args = ["acquire", "--socket", socketPath, "--holder", GetString(payload, "holder") ?? string.Empty, "--json"];
        if (GetString(payload, "project") is { } proj) { args.AddRange(["--project", proj]); }
        if (GetBool(payload, "ephemeral")) { args.Add("--ephemeral"); }
        if (payload?.TryGetProperty("allow_hosts", out var ah) == true && ah.ValueKind == JsonValueKind.Array)
        {
            foreach (var h in ah.EnumerateArray()) { if (h.GetString() is { Length: > 0 } val) { args.AddRange(["--allow-host", val]); } }
        }
        return args;
    }

    private List<string> BuildExecArgs(JsonElement? payload, out string stdinData)
    {
        stdinData = JsonSerializer.Serialize(new OrchestratorIpcEnvelopeRequest("exec", Guid.NewGuid().ToString("N"), payload), WorkspaceJsonContext.Default.OrchestratorIpcEnvelopeRequest) + "\n";
        return ["sh", "-c", StdioUnixSocketRelayScript, "sh", socketPath];
    }

    private List<string> BuildFsArgs(JsonElement? payload, out string stdinData)
    {
        var op = GetString(payload, "op") ?? "read";
        var target = GetString(payload, "target") ?? "@main";
        List<string> args = ["fs", op, target, "--socket", socketPath, "--stdin-json", "--json"];
        if (GetString(payload, "project") is { } fsProj) { args.AddRange(["--project", fsProj]); }
        stdinData = payload?.GetRawText() ?? "{}";
        return args;
    }

    private List<string> BuildReleaseArgs(JsonElement? payload)
    {
        List<string> args = ["release", GetString(payload, "slot_id") ?? string.Empty, "--socket", socketPath, "--holder", GetString(payload, "holder") ?? string.Empty, "--json"];
        if (GetBool(payload, "discard")) { args.Add("--discard"); }
        return args;
    }

    private List<string> BuildAuthUnlockArgs(JsonElement? payload, out string stdinData)
    {
        List<string> args = ["auth-unlock", "--socket", socketPath, "--kind", GetString(payload, "kind") ?? "forge", "--json"];
        if (GetString(payload, "key") is { } key) { args.AddRange(["--key", key]); }
        else if (GetString(payload, "project") is { } proj) { args.AddRange(["--project", proj]); }
        stdinData = (GetString(payload, "token") ?? string.Empty) + "\n";
        return args;
    }

    private static OrchestratorIpcEnvelopeResponse ParseCliResponse(string method, int exitCode, string stdout, string stderr)
    {
        if (exitCode == 0 && !string.IsNullOrWhiteSpace(stdout))
        {
            using var doc = JsonDocument.Parse(stdout);
            if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("ok", out _))
            {
                return JsonSerializer.Deserialize(stdout, WorkspaceJsonContext.Default.OrchestratorIpcEnvelopeResponse)
                    ?? new OrchestratorIpcEnvelopeResponse(false, null, new OrchestratorIpcError("ERR_DECODE", "Empty NDJSON response."), null);
            }
            return new OrchestratorIpcEnvelopeResponse(true, null, null, doc.RootElement.Clone());
        }
        if (method == "exec" && !string.IsNullOrWhiteSpace(stdout) && TryParseExecJson(stdout, out var execResp)) { return execResp; }
        var msg = string.IsNullOrWhiteSpace(stderr) ? stdout : stderr;
        return new OrchestratorIpcEnvelopeResponse(false, null, new OrchestratorIpcError("ERR_INTERNAL", msg.Trim()), null);
    }

    private static bool TryParseExecJson(string stdout, out OrchestratorIpcEnvelopeResponse response)
    {
        try
        {
            using var doc = JsonDocument.Parse(stdout);
            if (doc.RootElement.TryGetProperty("exit_code", out _))
            {
                response = new OrchestratorIpcEnvelopeResponse(true, null, null, doc.RootElement.Clone());
                return true;
            }
        }
        catch (JsonException ex) { _ = ex; }
        response = null!;
        return false;
    }

    private static string? GetString(JsonElement? payload, string name)
        => payload is { ValueKind: JsonValueKind.Object } obj && obj.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString() : null;

    private static bool GetBool(JsonElement? payload, string name)
        => payload is { ValueKind: JsonValueKind.Object } obj && obj.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.True;
}
