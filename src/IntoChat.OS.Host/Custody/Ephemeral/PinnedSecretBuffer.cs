using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace IntoChat.OS.Host.Custody.Ephemeral;

public sealed unsafe partial class PinnedSecretBuffer : IDisposable
{
    private const int DefaultPageAlignment = 4096;
    private const int ProtReadWrite = 0x1 | 0x2;
    private const int MapPrivateAnonymousLinux = 0x02 | 0x20;
    private const int MadvDontDumpLinux = 16;

    private readonly Lock _gate = new();
    private readonly int _length;
    private readonly int _allocatedBytes;
    private readonly bool _usedMmap;
    private readonly bool _lockedInRam;
    private byte* _ptr;
    private volatile bool _zeroized;
    private volatile bool _disposed;

    public PinnedSecretBuffer(ReadOnlySpan<byte> secret)
    {
        if (secret.IsEmpty)
        {
            throw new ArgumentException("Secret buffer cannot be empty.", nameof(secret));
        }

        _length = secret.Length;
        var pageSize = Math.Max(DefaultPageAlignment, Environment.SystemPageSize);
        _allocatedBytes = (_length + pageSize - 1) / pageSize * pageSize;
        var allocated = AllocatePinned(_allocatedBytes, pageSize);
        _ptr = (byte*)allocated.Ptr;
        _usedMmap = allocated.UsedMmap;
        _lockedInRam = allocated.LockedInRam;
        secret.CopyTo(new Span<byte>(_ptr, _length));
    }

    public int Length => _length;
    public bool IsLockedInRam => _lockedInRam;
    public bool IsZeroized => _zeroized;

    public byte[] InspectRawBytesForVerification()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return new ReadOnlySpan<byte>(_ptr, _length).ToArray();
        }
    }

    public TResult UseSecret<TResult>(ReadOnlySpanFunc<byte, TResult> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        lock (_gate)
        {
            if (_disposed || _zeroized)
            {
                throw new ObjectDisposedException(nameof(PinnedSecretBuffer), "Pinned secret buffer has been zeroized and locked out.");
            }

            return action(new ReadOnlySpan<byte>(_ptr, _length));
        }
    }

    public void Zeroize()
    {
        lock (_gate)
        {
            if (_ptr is not null)
            {
                CryptographicOperations.ZeroMemory(new Span<byte>(_ptr, _allocatedBytes));
            }

            _zeroized = true;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            ReleaseMemory();
            _zeroized = true;
            _disposed = true;
        }
    }

    private void ReleaseMemory()
    {
        if (_ptr is null)
        {
            return;
        }

        CryptographicOperations.ZeroMemory(new Span<byte>(_ptr, _allocatedBytes));
        if (_usedMmap && OperatingSystem.IsLinux())
        {
            if (_lockedInRam)
            {
                _ = LinuxMunlock((nint)_ptr, (nuint)_allocatedBytes);
            }

            _ = LinuxMunmap((nint)_ptr, (nuint)_allocatedBytes);
        }
        else
        {
            if (_lockedInRam && OperatingSystem.IsWindows())
            {
                _ = WindowsVirtualUnlock((nint)_ptr, (nuint)_allocatedBytes);
            }

            NativeMemory.AlignedFree(_ptr);
        }

        _ptr = null;
    }

    private static (nint Ptr, bool UsedMmap, bool LockedInRam) AllocatePinned(int allocatedBytes, int pageSize)
    {
        if (OperatingSystem.IsLinux())
        {
            var mapped = LinuxMmap(nint.Zero, (nuint)allocatedBytes, ProtReadWrite, MapPrivateAnonymousLinux, -1, 0);
            if (mapped == -1 || mapped == nint.Zero)
            {
                throw new InvalidOperationException($"Linux mmap failed allocating {allocatedBytes} bytes for PinnedSecretBuffer.");
            }

            _ = LinuxMadvise(mapped, (nuint)allocatedBytes, MadvDontDumpLinux);
            return (mapped, true, LinuxMlock(mapped, (nuint)allocatedBytes) == 0);
        }

        var ptr = (byte*)NativeMemory.AlignedAlloc((nuint)allocatedBytes, (nuint)pageSize);
        NativeMemory.Clear(ptr, (nuint)allocatedBytes);
        var locked = OperatingSystem.IsWindows() && WindowsVirtualLock((nint)ptr, (nuint)allocatedBytes);
        return ((nint)ptr, false, locked);
    }

    [LibraryImport("libc", EntryPoint = "mmap", SetLastError = true)]
    private static partial nint LinuxMmap(nint addr, nuint length, int prot, int flags, int fd, long offset);

    [LibraryImport("libc", EntryPoint = "mlock", SetLastError = true)]
    private static partial int LinuxMlock(nint addr, nuint len);

    [LibraryImport("libc", EntryPoint = "munlock", SetLastError = true)]
    private static partial int LinuxMunlock(nint addr, nuint len);

    [LibraryImport("libc", EntryPoint = "madvise", SetLastError = true)]
    private static partial int LinuxMadvise(nint addr, nuint length, int advice);

    [LibraryImport("libc", EntryPoint = "munmap", SetLastError = true)]
    private static partial int LinuxMunmap(nint addr, nuint length);

    [LibraryImport("kernel32.dll", EntryPoint = "VirtualLock", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool WindowsVirtualLock(nint lpAddress, nuint dwSize);

    [LibraryImport("kernel32.dll", EntryPoint = "VirtualUnlock", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool WindowsVirtualUnlock(nint lpAddress, nuint dwSize);
}

public delegate TResult ReadOnlySpanFunc<T, out TResult>(ReadOnlySpan<T> span);
