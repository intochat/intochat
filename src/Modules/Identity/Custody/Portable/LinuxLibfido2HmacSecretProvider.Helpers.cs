using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace IntoChat.OS.Host.Custody.Portable;

public sealed partial class LinuxLibfido2HmacSecretProvider
{
    private static string DiscoverFirstFido2DevicePath()
    {
        var devList = Libfido2Native.FidoDevInfoNew(Libfido2Native.MaxDevices);
        if (devList == nint.Zero)
        {
            throw new CryptographicException("libfido2 failed allocating fido_dev_info_t list.");
        }

        try
        {
            CheckFido(Libfido2Native.FidoDevInfoManifest(devList, Libfido2Native.MaxDevices, out var found), "fido_dev_info_manifest");
            if (found == 0)
            {
                throw new CryptographicException("No USB/HID CTAP2 FIDO2 security key detected on /dev/hidraw*.");
            }

            var path = Marshal.PtrToStringUTF8(Libfido2Native.FidoDevInfoPath(Libfido2Native.FidoDevInfoPtr(devList, 0)));
            return string.IsNullOrWhiteSpace(path)
                ? throw new CryptographicException("Detected FIDO2 authenticator reported an empty device path.")
                : path;
        }
        finally { Libfido2Native.FidoDevInfoFree(ref devList, Libfido2Native.MaxDevices); }
    }

    private static void EnsureLinuxAndInitialized()
    {
        if (!OperatingSystem.IsLinux())
        {
            throw new PlatformNotSupportedException("LinuxLibfido2HmacSecretProvider requires Linux /dev/hidraw* and libfido2.so.1.");
        }

        Libfido2Native.FidoInit(0);
    }

    private static byte[]? CreateNullTerminatedSecret(ReadOnlySpan<byte> pin)
    {
        if (pin.IsEmpty)
        {
            return null;
        }

        var buf = new byte[pin.Length + 1];
        pin.CopyTo(buf);
        buf[pin.Length] = 0;
        return buf;
    }

    private static void CheckFido(int rc, string operation)
    {
        if (rc == Libfido2Native.FidoOk)
        {
            return;
        }

        var errPtr = Libfido2Native.FidoStrerr(rc);
        var errText = errPtr != nint.Zero ? Marshal.PtrToStringUTF8(errPtr) : $"rc={rc}";
        throw new CryptographicException($"CTAP2 FIDO2 operation '{operation}' failed: {errText} ({rc}).");
    }
}
