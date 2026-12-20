using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using IntoChat.OS.Boot.Contracts;
using IntoChat.OS.Host.Execution;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Cli;

internal sealed partial class WarmAgyProcess(
    string model,
    string effort,
    string? workingDirectory,
    string? initialConversationId,
    TimeProvider clock,
    ILogger logger) : IDisposable
{
    private readonly StringBuilder _stderr = new();
    private Process? _process;

    public SemaphoreSlim Gate { get; } = new(1, 1);
    public string Model => model;
    public string Effort => effort;
    public string? WorkingDirectory => workingDirectory;
    public string? ConversationId { get; private set; } = initialConversationId;
    public DateTimeOffset LastTouchedUtc { get; private set; } = clock.GetUtcNow();

    public bool EnsureStarted()
    {
        if (_process is { HasExited: false }) { return true; }
        DisposeProcessOnly();
        var proc = new Process { StartInfo = CreateProcessStartInfo() };
        if (!proc.Start())
        {
            proc.Dispose();
            return false;
        }

        try
        {
            HostProcess.TryBindToParentLifetime(proc, logger);
        }
        catch (InvalidOperationException ex)
        {
            LogJobBindFailed(logger, ex);
            KillSafe(proc);
            proc.Dispose();
            return false;
        }

        _stderr.Clear();
        _ = DrainStderrAsync(proc.StandardError);
        _process = proc;
        LastTouchedUtc = clock.GetUtcNow();
        return true;
    }

    public async IAsyncEnumerable<AntigravityStreamChunk> ExecuteTurnStreamAsync(
        string prompt, int timeoutSeconds, [EnumeratorCancellation] CancellationToken ct)
    {
        var proc = _process ?? throw new InvalidOperationException("Warm agy process is not running.");
        var started = Stopwatch.GetTimestamp();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(timeoutSeconds, 5, 600)));

        var linePayload = AntigravityAgent.BuildStreamInputLine(prompt);
        await proc.StandardInput.WriteAsync(linePayload.AsMemory(), deadline.Token).ConfigureAwait(false);
        await proc.StandardInput.FlushAsync(deadline.Token).ConfigureAwait(false);

        var channel = Channel.CreateUnbounded<AntigravityStreamChunk>(new UnboundedChannelOptions { SingleReader = true, SingleWriter = true });
        var pumpTask = PumpEventsAsync(proc, started, channel.Writer, deadline.Token);
        await foreach (var item in channel.Reader.ReadAllAsync(ct).ConfigureAwait(false))
        {
            yield return item;
        }

        await pumpTask.ConfigureAwait(false);
        LastTouchedUtc = clock.GetUtcNow();
    }

    public void Dispose() => DisposeProcessOnly();

    private async Task PumpEventsAsync(
        Process proc, long startedTimestamp, ChannelWriter<AntigravityStreamChunk> writer, CancellationToken token)
    {
        var streamedText = new StringBuilder();
        try
        {
            while (await proc.StandardOutput.ReadLineAsync(token).ConfigureAwait(false) is { } rawLine)
            {
                var line = rawLine.Trim();
                if (line.Length == 0 || line[0] != '{') { continue; }
                if (!TryParseEvent(line, streamedText, startedTimestamp, out var delta, out var final)) { continue; }
                if (!string.IsNullOrEmpty(delta)) { writer.TryWrite(new AntigravityStreamChunk(delta, null)); }
                if (final is not null)
                {
                    writer.TryWrite(new AntigravityStreamChunk(null, final));
                    return;
                }
            }

            var elapsedMs = (int)Stopwatch.GetElapsedTime(startedTimestamp).TotalMilliseconds;
            var exit = proc.HasExited ? (proc.ExitCode == 0 ? 1 : proc.ExitCode) : 1;
            string err;
            lock (_stderr) { err = _stderr.ToString().Trim(); }
            writer.TryWrite(new AntigravityStreamChunk(null, new AgentReply(streamedText.ToString(), ConversationId, exit, string.IsNullOrEmpty(err) ? "agy stream closed before result." : err, elapsedMs)));
        }
        finally
        {
            writer.TryComplete();
        }
    }

    private bool TryParseEvent(string jsonLine, StringBuilder streamedText, long startedTimestamp, out string? textDelta, out AgentReply? finalReply)
    {
        textDelta = null;
        finalReply = null;
        try
        {
            using var doc = JsonDocument.Parse(jsonLine);
            var root = doc.RootElement;
            var ev = root.TryGetProperty("event", out var evProp) && evProp.ValueKind == JsonValueKind.String ? evProp.GetString() : null;
            if (string.Equals(ev, "init", StringComparison.Ordinal)
                && root.TryGetProperty("conversation_id", out var initCid) && initCid.ValueKind == JsonValueKind.String)
            {
                ConversationId = initCid.GetString() ?? ConversationId;
                return true;
            }

            if (string.Equals(ev, "step_update", StringComparison.Ordinal)
                && root.TryGetProperty("step_update", out var step) && step.ValueKind == JsonValueKind.Object)
            {
                if (step.TryGetProperty("conversation_id", out var scid) && scid.ValueKind == JsonValueKind.String) { ConversationId = scid.GetString() ?? ConversationId; }
                if (step.TryGetProperty("step_type", out var st) && string.Equals(st.GetString(), "agent_response", StringComparison.Ordinal)
                    && step.TryGetProperty("text_delta", out var td) && td.ValueKind == JsonValueKind.String)
                {
                    textDelta = td.GetString();
                    if (!string.IsNullOrEmpty(textDelta)) { streamedText.Append(textDelta); }
                }

                return true;
            }

            if (string.Equals(ev, "result", StringComparison.Ordinal))
            {
                var resObj = root.TryGetProperty("result", out var nested) && nested.ValueKind == JsonValueKind.Object ? nested : root;
                var elapsedMs = (int)Stopwatch.GetElapsedTime(startedTimestamp).TotalMilliseconds;
                var parsed = AntigravityJson.ParseResultElement(resObj, streamedText.ToString(), elapsedMs);
                ConversationId = parsed.ConversationId ?? ConversationId;
                finalReply = parsed with { ConversationId = ConversationId };
                return true;
            }
        }
        catch (JsonException ex)
        {
            LogMalformedStreamLine(logger, ex);
        }

        return false;
    }

    private ProcessStartInfo CreateProcessStartInfo()
    {
        var psi = new ProcessStartInfo(ExecutableLocator.Resolve(AntigravityAgent.BinaryName))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = !string.IsNullOrWhiteSpace(workingDirectory) && Directory.Exists(workingDirectory)
                ? workingDirectory.Trim()
                : Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "intochat-agy-headless")).FullName,
        };

        string[] baseArgs = ["--input-format", "stream-json", "--output-format", "stream-json", "-p", string.Empty, "--disable-slash-commands", "--model", model, "--effort", effort];
        foreach (var arg in baseArgs) { psi.ArgumentList.Add(arg); }
        if (!string.IsNullOrWhiteSpace(ConversationId))
        {
            psi.ArgumentList.Add("--conversation");
            psi.ArgumentList.Add(ConversationId.Trim());
        }

        ChildEnvironmentPolicy.Scrub(psi);
        psi.Environment.Remove("SSL_CERT_FILE");
        psi.Environment.Remove("SSL_CERT_DIR");
        psi.Environment.Remove("NODE_EXTRA_CA_CERTS");
        return psi;
    }

    private async Task DrainStderrAsync(StreamReader reader)
    {
        try
        {
            while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line)
            {
                lock (_stderr)
                {
                    if (_stderr.Length < 16_384) { _stderr.AppendLine(line); }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            LogStderrClosed(logger, ex);
        }
    }

    private void DisposeProcessOnly()
    {
        if (_process is not { } proc) { return; }
        _process = null;
        KillSafe(proc);
        proc.Dispose();
    }

    private void KillSafe(Process proc)
    {
        try
        {
            if (!proc.HasExited) { proc.Kill(entireProcessTree: true); }
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or Win32Exception)
        {
            LogProcessAlreadyExited(logger, ex);
        }
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Failed to bind warm agy process to Windows Job Object.")]
    private static partial void LogJobBindFailed(ILogger logger, Exception ex);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Skipped malformed NDJSON line from warm agy stream.")]
    private static partial void LogMalformedStreamLine(ILogger logger, Exception ex);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Warm agy stderr stream closed.")]
    private static partial void LogStderrClosed(ILogger logger, Exception ex);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Warm agy process already exited during teardown.")]
    private static partial void LogProcessAlreadyExited(ILogger logger, Exception ex);
}
