using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Options;

namespace Nvidia.Software.Spark.Internal;

internal readonly record struct SparkProcessResult(int ExitCode, string StdOut, string StdErr);

internal interface ISparkProcessRunner
{
    Task<SparkProcessResult> RunAsync(string fileName, IEnumerable<string> args, TimeSpan timeout, CancellationToken ct);
}

internal interface ISparkNodeMemoryReader
{
    SparkNodeMemoryWire ReadLocal();

    /// <summary>Null when this machine has no worker node to ask, or the worker did not answer.</summary>
    Task<SparkNodeMemoryWire?> ReadWorkerAsync(CancellationToken ct);
}

internal interface ISparkFileProbe
{
    bool Exists(string path);
}

/// <summary>Opens the UDP port that discovery requests arrive at.</summary>
internal interface ISparkDatagramPort
{
    ISparkDatagramSocket Open(int port);
}

internal interface ISparkDatagramSocket : IDisposable
{
    ValueTask<UdpReceiveResult> ReceiveAsync(CancellationToken ct);

    ValueTask SendAsync(ReadOnlyMemory<byte> datagram, IPEndPoint to, CancellationToken ct);
}

internal sealed class SparkProcessRunner : ISparkProcessRunner
{
    public async Task<SparkProcessResult> RunAsync(string fileName, IEnumerable<string> args, TimeSpan timeout, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(fileName)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var arg in args) { psi.ArgumentList.Add(arg); }

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException($"Failed to start {fileName}.");
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);

        var outTask = proc.StandardOutput.ReadToEndAsync(cts.Token);
        var errTask = proc.StandardError.ReadToEndAsync(cts.Token);
        try
        {
            await proc.WaitForExitAsync(cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { proc.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            throw;
        }

        return new SparkProcessResult(proc.ExitCode, await outTask.ConfigureAwait(false), await errTask.ConfigureAwait(false));
    }
}

internal sealed class SparkNodeMemoryReader(ISparkProcessRunner processes, IOptions<NvidiaSparkOptions> options) : ISparkNodeMemoryReader
{
    private readonly NvidiaSparkOptions _opts = options.Value;

    public SparkNodeMemoryWire ReadLocal()
    {
        if (OperatingSystem.IsLinux() && File.Exists("/proc/meminfo"))
        {
            var pressure = string.Empty;
            try
            {
                pressure = File.ReadAllText("/proc/pressure/memory");
            }
            catch (IOException)
            {
                // A kernel started without pressure accounting has no such file, or refuses to read it.
            }

            return NvidiaSparkClusterService.ParseMemInfo(
                $"{File.ReadAllText("/proc/meminfo")}\n{File.ReadAllText("/proc/vmstat")}\n{pressure}\npagesize {Environment.SystemPageSize}");
        }

        return new SparkNodeMemoryWire(0, 0, 0, 0);
    }

    public async Task<SparkNodeMemoryWire?> ReadWorkerAsync(CancellationToken ct)
    {
        if (!OperatingSystem.IsLinux() || string.IsNullOrWhiteSpace(_opts.WorkerSshHost))
        {
            return null;
        }

        var res = await processes.RunAsync(
            "ssh",
            [
                "-o", "BatchMode=yes", "-o", "ConnectTimeout=2", $"{_opts.WorkerSshUser}@{_opts.WorkerSshHost}",
                "cat /proc/meminfo && { cat /proc/vmstat /proc/pressure/memory 2>/dev/null; echo pagesize $(getconf PAGESIZE); }",
            ],
            TimeSpan.FromSeconds(3),
            ct).ConfigureAwait(false);

        return res.ExitCode == 0 && !string.IsNullOrWhiteSpace(res.StdOut)
            ? NvidiaSparkClusterService.ParseMemInfo(res.StdOut)
            : null;
    }
}

internal sealed class SparkFileProbe : ISparkFileProbe
{
    public bool Exists(string path) => File.Exists(path);
}

internal sealed class SparkDatagramPort : ISparkDatagramPort
{
    public ISparkDatagramSocket Open(int port) => new SparkDatagramSocket(new UdpClient(port));
}

internal sealed class SparkDatagramSocket(UdpClient udp) : ISparkDatagramSocket
{
    public ValueTask<UdpReceiveResult> ReceiveAsync(CancellationToken ct) => udp.ReceiveAsync(ct);

    public async ValueTask SendAsync(ReadOnlyMemory<byte> datagram, IPEndPoint to, CancellationToken ct)
        => await udp.SendAsync(datagram, to, ct).ConfigureAwait(false);

    public void Dispose() => udp.Dispose();
}
