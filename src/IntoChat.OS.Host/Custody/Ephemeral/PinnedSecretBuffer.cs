using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace IntoChat.OS.Host.Custody.Ephemeral;

/// <summary>
/// Non-swappable, non-dumpable unmanaged secret memory buffer:
/// <list type="bullet">
/// <item>Linux: allocates page-aligned anonymous memory via <c>mmap(MAP_PRIVATE | MAP_ANONYMOUS)</c>, locks pages in DRAM via <c>mlock()</c>, and excludes pages from core dumps via <c>madvise(MADV_DONTDUMP)</c>.</item>
/// <item>Windows: allocates 4 KiB-aligned unmanaged memory via <see cref="NativeMemory.AlignedAlloc"/> and pins working-set pages via <c>VirtualLock</c>.</item>
/// </list>
/// Synchronous <see cref="Zeroize"/> wipes every byte with <see cref="CryptographicOperations.ZeroMemory"/> before unlocking or freeing.
/// </summary>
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

        if (OperatingSystem.IsLinux())
        {
            var mapped = LinuxMmap(nint.Zero, (nuint)_allocatedBytes, ProtReadWrite, MapPrivateAnonymousLinux, -1, 0);
            if (mapped == -1 || mapped == nint.Zero)
            {
                throw new InvalidOperationException($"Linux mmap failed allocating {_allocatedBytes} bytes for PinnedSecretBuffer.");
            }

            _ptr = (byte*)mapped;
            _usedMmap = true;
            _ = LinuxMadvise(mapped, (nuint)_allocatedBytes, MadvDontDumpLinux);
            _lockedInRam = LinuxMlock(mapped, (nuint)_allocatedBytes) == 0;
        }
        else
        {
            _ptr = (byte*)NativeMemory.AlignedAlloc((nuint)_allocatedBytes, (nuint)pageSize);
            NativeMemory.Clear(_ptr, (nuint)_allocatedBytes);
            if (OperatingSystem.IsWindows())
            {
                _lockedInRam = WindowsVirtualLock((nint)_ptr, (nuint)_allocatedBytes);
            }
        }

        secret.CopyTo(new Span<byte>(_ptr, _length));
    }

    public int Length => _length;

    public bool IsLockedInRam => _lockedInRam;

    public bool IsZeroized => _zeroized;

    /// <summary>
    /// Reads a snapshot of the raw allocated bytes (even after <see cref="Zeroize"/>, before <see cref="Dispose"/>)
    /// so security tests can assert every byte in the locked page equals <c>0x00</c>.
    /// </summary>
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

            if (_ptr is not null)
            {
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

            _zeroized = true;
            _disposed = true;
        }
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
