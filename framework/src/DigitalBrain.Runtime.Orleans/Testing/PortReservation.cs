using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace DigitalBrain.Runtime.Orleans.Testing;

public static class PortReservation
{
    private const string GlobalMutexName = @"Global\DigitalBrain_PortReservation_Mutex";
    private const string LocalMutexName = @"Local\DigitalBrain_PortReservation_Mutex";

    public const int MinPort = 21000;
    public const int MaxPort = 29000;

    private static readonly object ProcessLock = new();
    private static int _nextPort = MinPort;
    private static string LockDirectoryPath => Path.Combine(Path.GetTempPath(), "digitalbrain-port-locks");

    public static PortLease ReservePair()
    {
        lock (ProcessLock)
        {
            using var crossProcessLock = CrossProcessMutexLock.Acquire();
            var directory = LockDirectoryPath;
            _ = Directory.CreateDirectory(directory);
            var activeListeners = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Select(e => e.Port).ToHashSet();
            var ports = new int[2];
            var lockFiles = new FileStream[2];
            for (var i = 0; i < 2; i++)
            {
                if (!TryReservePort(i, directory, activeListeners, ports, lockFiles))
                {
                    CleanupPartial(directory, ports, lockFiles, i);
                    throw new InvalidOperationException($"Unable to allocate an available port in range {MinPort}-{MaxPort}.");
                }
            }
            return new PortLease(ports[0], ports[1], lockFiles);
        }
    }

    private static bool TryReservePort(int index, string directory, HashSet<int> activeListeners, int[] ports, FileStream[] lockFiles)
    {
        var totalPortsInRange = MaxPort - MinPort + 1;
        for (var attempts = 0; attempts < totalPortsInRange; attempts++)
        {
            var candidate = NextCandidate();
            if ((index == 1 && candidate == ports[0]) || activeListeners.Contains(candidate) || !IsTcpPortAvailable(candidate)) { continue; }
            if (TryLock(Path.Combine(directory, $"{candidate}.lock")) is not { } file) { continue; }
            ports[index] = candidate;
            lockFiles[index] = file;
            return true;
        }
        return false;
    }

    private static int NextCandidate()
    {
        var candidate = _nextPort++;
        if (_nextPort > MaxPort) { _nextPort = MinPort; }
        return candidate;
    }

    private static void CleanupPartial(string directory, int[] ports, FileStream[] lockFiles, int count)
    {
        for (var cleanup = 0; cleanup < count; cleanup++)
        {
            lockFiles[cleanup].Dispose();
            try { File.Delete(Path.Combine(directory, $"{ports[cleanup]}.lock")); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _ = ex; }
        }
    }

    private static bool IsTcpPortAvailable(int port)
    {
        try { using var listener = new TcpListener(IPAddress.Loopback, port); listener.Start(); return true; }
        catch (SocketException) { return false; }
    }

    private static FileStream? TryLock(string path)
    {
        try { return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    private sealed class CrossProcessMutexLock : IDisposable
    {
        private readonly Mutex _mutex;
        private readonly bool _hasHandle;

        private CrossProcessMutexLock(Mutex mutex, bool hasHandle) { _mutex = mutex; _hasHandle = hasHandle; }

        public static CrossProcessMutexLock Acquire()
        {
            var mutex = OpenMutex();
            var hasHandle = false;
            try
            {
                hasHandle = WaitForHandle(mutex);
                if (!hasHandle) { throw new TimeoutException("Timed out waiting for DigitalBrain port reservation mutex."); }
                return new CrossProcessMutexLock(mutex, true);
            }
            catch { if (hasHandle) { mutex.ReleaseMutex(); } mutex.Dispose(); throw; }
        }

        private static Mutex OpenMutex()
        {
            try { return new Mutex(false, GlobalMutexName); }
            catch (Exception ex) when (ex is UnauthorizedAccessException or PlatformNotSupportedException) { return new Mutex(false, LocalMutexName); }
        }

        private static bool WaitForHandle(Mutex mutex)
        {
            try { return mutex.WaitOne(TimeSpan.FromSeconds(30), false); }
            catch (AbandonedMutexException) { return true; }
        }

        public void Dispose()
        {
            if (_hasHandle)
            {
                try { _mutex.ReleaseMutex(); }
                catch (ApplicationException ex) { _ = ex; }
            }
            _mutex.Dispose();
        }
    }
}

public sealed class PortLease : IDisposable
{
    private readonly FileStream[] _locks;
    private int _disposed;

    internal PortLease(int siloPort, int gatewayPort, FileStream[] locks) { SiloPort = siloPort; GatewayPort = gatewayPort; _locks = locks; }

    public int SiloPort { get; }
    public int GatewayPort { get; }
    public void Deconstruct(out int siloPort, out int gatewayPort) { siloPort = SiloPort; gatewayPort = GatewayPort; }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) { return; }
        foreach (var file in _locks)
        {
            try { file.Dispose(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _ = ex; }
        }
    }
}
