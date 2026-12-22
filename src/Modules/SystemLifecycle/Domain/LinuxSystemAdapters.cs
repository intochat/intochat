using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace IntoChat.SystemLifecycle.Domain;

public interface IMountSyscall
{
    void EnsureDirectory(string path, int octalPermissions = 493);
    int Mount(string source, string target, string filesystemType, ulong mountFlags, string? data, out int errno);
}

public interface IEfiVariableStore
{
    void WriteVariable(Guid vendorGuid, string variableName, ReadOnlySpan<byte> payload, bool clearVariable = false);
}

public interface ISupervisedProcessSpawner
{
    IDisposable? TrySpawn(SupervisedServiceSpec spec);
    void StopProcess(string serviceName, IDisposable? handle);
}

public sealed record PrivilegedToolInvocation(
    string ExecutablePath,
    IReadOnlyList<string> Arguments,
    byte[]? StandardInputBytes = null);

public interface IPrivilegedToolRunner
{
    Task<(int ExitCode, string Stdout, string Stderr)> RunAsync(PrivilegedToolInvocation invocation, CancellationToken ct);
}

internal sealed class LinuxProcessToolRunner : IPrivilegedToolRunner
{
    public static LinuxProcessToolRunner Instance { get; } = new();

    public async Task<(int ExitCode, string Stdout, string Stderr)> RunAsync(PrivilegedToolInvocation invocation, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(invocation);
        var psi = new ProcessStartInfo(invocation.ExecutablePath)
        {
            UseShellExecute = false,
            RedirectStandardInput = invocation.StandardInputBytes is not null,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (var arg in invocation.Arguments) { psi.ArgumentList.Add(arg); }

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException($"Could not start '{invocation.ExecutablePath}'.");
        if (invocation.StandardInputBytes is { } stdin)
        {
            await proc.StandardInput.BaseStream.WriteAsync(stdin, ct).ConfigureAwait(false);
            await proc.StandardInput.BaseStream.FlushAsync(ct).ConfigureAwait(false);
            proc.StandardInput.Close();
        }

        var outTask = proc.StandardOutput.ReadToEndAsync(ct);
        var errTask = proc.StandardError.ReadToEndAsync(ct);
        await proc.WaitForExitAsync(ct).ConfigureAwait(false);
        return (proc.ExitCode, await outTask.ConfigureAwait(false), await errTask.ConfigureAwait(false));
    }
}

public sealed class LinuxEfivarfsStore(string efivarsDirectory = "/sys/firmware/efi/efivars") : IEfiVariableStore
{
    public const uint DefaultNvBsRtAttributes = 0x00000007U;

    public string EfivarsDirectory { get; } = efivarsDirectory;

    public void WriteVariable(Guid vendorGuid, string variableName, ReadOnlySpan<byte> payload, bool clearVariable = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(variableName);
        if (!Directory.Exists(EfivarsDirectory))
        {
            return;
        }

        var path = Path.Combine(EfivarsDirectory, $"{variableName}-{vendorGuid:D}");
        if (clearVariable)
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }

            return;
        }

        var buf = new byte[4 + payload.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(0, 4), DefaultNvBsRtAttributes);
        payload.CopyTo(buf.AsSpan(4));
        File.WriteAllBytes(path, buf);
    }
}

internal sealed class PosixOrFailClosedMountSyscall : IMountSyscall
{
    public static PosixOrFailClosedMountSyscall Instance { get; } = new();

    public void EnsureDirectory(string path, int octalPermissions = 493) => _ = Directory.CreateDirectory(path);

    public int Mount(string source, string target, string filesystemType, ulong mountFlags, string? data, out int errno)
    {
        if (!OperatingSystem.IsLinux())
        {
            if (!string.Equals(Path.GetFullPath(target), Path.GetFullPath("/boot"), StringComparison.OrdinalIgnoreCase))
            {
                _ = Directory.CreateDirectory(target);
                errno = 0;
                return 0;
            }

            errno = 95;
            return -1;
        }

        var rc = LibcMount(source, target, filesystemType, (nuint)mountFlags, data);
        errno = rc == 0 ? 0 : Marshal.GetLastPInvokeError();
        return rc;
    }

    [DllImport("libc", EntryPoint = "mount", SetLastError = true, ExactSpelling = true)]
    private static extern int LibcMount(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string source,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string target,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string filesystemtype,
        nuint mountflags,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string? data);
}

internal sealed class LinuxDaemonProcessSpawner : ISupervisedProcessSpawner
{
    public static LinuxDaemonProcessSpawner Instance { get; } = new();

    public IDisposable? TrySpawn(SupervisedServiceSpec spec)
    {
        if (!OperatingSystem.IsLinux() || !File.Exists(spec.ExecutablePath))
        {
            return null;
        }

        var psi = new ProcessStartInfo(spec.ExecutablePath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var arg in spec.Arguments)
        {
            psi.ArgumentList.Add(arg);
        }

        return Process.Start(psi);
    }

    public void StopProcess(string serviceName, IDisposable? handle)
    {
        if (handle is not Process proc)
        {
            return;
        }

        try
        {
            if (!proc.HasExited)
            {
                proc.Kill(entireProcessTree: true);
                _ = proc.WaitForExit(3000);
            }
        }
        catch (InvalidOperationException ex)
        {
            Trace.TraceInformation("Supervised process '{0}' already exited: {1}", serviceName, ex.Message);
        }
        finally
        {
            proc.Dispose();
        }
    }
}
