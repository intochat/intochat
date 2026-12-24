using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;

namespace IntoChat.Host.Custody;

public sealed partial class MacOsKeychainRootKeyStore : IRootKeyStore
{
    public const string DefaultServiceName = "io.intochat.os.masterkey";
    public const string DefaultKeychainAccount = "master-root-v1";
    public const int RootKeyBytes = 32;

    private const string CfLib = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private const string SecLib = "/System/Library/Frameworks/Security.framework/Security";
    private const int ErrSecSuccess = 0;
    private const int ErrSecDuplicateItem = -25299;
    private const int ErrSecItemNotFound = -25300;
    private const uint KcfStringEncodingUtf8 = 0x08000100;

    private readonly string _serviceName;
    private readonly string _keychainAccount;
    private readonly Lock _gate = new();
    private byte[]? _cached;

    [SupportedOSPlatform("macos")]
    public MacOsKeychainRootKeyStore(
        string serviceName = DefaultServiceName,
        string keychainAccount = DefaultKeychainAccount)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serviceName);
        ArgumentException.ThrowIfNullOrWhiteSpace(keychainAccount);
        _serviceName = serviceName;
        _keychainAccount = keychainAccount;
    }

    [SupportedOSPlatform("macos")]
    public byte[] GetOrCreateRootKey()
    {
        lock (_gate)
        {
            if (_cached is not null)
            {
                return (byte[])_cached.Clone();
            }

            if (TryReadSecret(_serviceName, _keychainAccount, out var existing) && existing is not null)
            {
                if (existing.Length != RootKeyBytes)
                {
                    throw new CryptographicException($"macOS Keychain item '{_serviceName}/{_keychainAccount}' must be {RootKeyBytes} bytes, found {existing.Length}.");
                }

                _cached = existing;
                return (byte[])_cached.Clone();
            }

            var created = RandomNumberGenerator.GetBytes(RootKeyBytes);
            AddSecret(_serviceName, _keychainAccount, created);
            if (TryReadSecret(_serviceName, _keychainAccount, out var readBack) && readBack is { Length: RootKeyBytes })
            {
                CryptographicOperations.ZeroMemory(created);
                _cached = readBack;
                return (byte[])_cached.Clone();
            }

            _cached = created;
            return (byte[])_cached.Clone();
        }
    }

    private static bool TryReadSecret(string service, string account, out byte[]? secretBytes)
    {
        secretBytes = null;
        var query = CreateBaseQueryDictionary(service, account);
        try
        {
            CFDictionarySetValue(query, ReadSymbol(SecLib, "kSecReturnData"), ReadSymbol(CfLib, "kCFBooleanTrue"));
            CFDictionarySetValue(query, ReadSymbol(SecLib, "kSecMatchLimit"), ReadSymbol(SecLib, "kSecMatchLimitOne"));

            var status = SecItemCopyMatching(query, out var resultRef);
            if (status == ErrSecItemNotFound) { return false; }
            if (status != ErrSecSuccess) { throw new CryptographicException($"SecItemCopyMatching failed for '{service}' (OSStatus={status})."); }
            if (resultRef == IntPtr.Zero) { return false; }

            try
            {
                var len = (int)CFDataGetLength(resultRef);
                var ptr = CFDataGetBytePtr(resultRef);
                if (len <= 0 || ptr == IntPtr.Zero) { return false; }
                var data = new byte[len];
                Marshal.Copy(ptr, data, 0, len);
                secretBytes = data;
                return true;
            }
            finally { CFRelease(resultRef); }
        }
        finally { CFRelease(query); }
    }

    private static unsafe void AddSecret(string service, string account, ReadOnlySpan<byte> secretBytes)
    {
        var attrs = CreateBaseQueryDictionary(service, account);
        IntPtr dataRef = IntPtr.Zero;
        try
        {
            fixed (byte* pBytes = secretBytes) { dataRef = CFDataCreate(IntPtr.Zero, (IntPtr)pBytes, secretBytes.Length); }
            if (dataRef == IntPtr.Zero) { throw new CryptographicException("CFDataCreate returned null."); }

            CFDictionarySetValue(attrs, ReadSymbol(SecLib, "kSecValueData"), dataRef);
            CFDictionarySetValue(attrs, ReadSymbol(SecLib, "kSecAttrAccessible"), ReadSymbol(SecLib, "kSecAttrAccessibleAfterFirstUnlockThisDeviceOnly"));

            var status = SecItemAdd(attrs, out var addedRef);
            if (addedRef != IntPtr.Zero) { CFRelease(addedRef); }
            if (status is not (ErrSecSuccess or ErrSecDuplicateItem))
            {
                throw new CryptographicException($"SecItemAdd failed for '{service}' (OSStatus={status}).");
            }
        }
        finally
        {
            if (dataRef != IntPtr.Zero) { CFRelease(dataRef); }
            CFRelease(attrs);
        }
    }

    private static IntPtr CreateBaseQueryDictionary(string service, string account)
    {
        var cfHandle = NativeLibrary.Load(CfLib);
        var dict = CFDictionaryCreateMutable(
            IntPtr.Zero,
            8,
            NativeLibrary.GetExport(cfHandle, "kCFTypeDictionaryKeyCallBacks"),
            NativeLibrary.GetExport(cfHandle, "kCFTypeDictionaryValueCallBacks"));
        if (dict == IntPtr.Zero) { throw new CryptographicException("CFDictionaryCreateMutable returned null."); }

        var serviceCf = CFStringCreateWithCString(IntPtr.Zero, service, KcfStringEncodingUtf8);
        var accountCf = CFStringCreateWithCString(IntPtr.Zero, account, KcfStringEncodingUtf8);
        try
        {
            CFDictionarySetValue(dict, ReadSymbol(SecLib, "kSecClass"), ReadSymbol(SecLib, "kSecClassGenericPassword"));
            CFDictionarySetValue(dict, ReadSymbol(SecLib, "kSecAttrService"), serviceCf);
            CFDictionarySetValue(dict, ReadSymbol(SecLib, "kSecAttrAccount"), accountCf);
            return dict;
        }
        finally
        {
            if (serviceCf != IntPtr.Zero) { CFRelease(serviceCf); }
            if (accountCf != IntPtr.Zero) { CFRelease(accountCf); }
        }
    }

    private static IntPtr ReadSymbol(string lib, string name)
        => Marshal.ReadIntPtr(NativeLibrary.GetExport(NativeLibrary.Load(lib), name));

    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories), LibraryImport(SecLib)]
    private static partial int SecItemCopyMatching(IntPtr query, out IntPtr result);

    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories), LibraryImport(SecLib)]
    private static partial int SecItemAdd(IntPtr attributes, out IntPtr result);

    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories), LibraryImport(CfLib)]
    private static partial IntPtr CFDictionaryCreateMutable(IntPtr allocator, nint capacity, IntPtr keyCallBacks, IntPtr valueCallBacks);

    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories), LibraryImport(CfLib)]
    private static partial void CFDictionarySetValue(IntPtr theDict, IntPtr key, IntPtr value);

    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories), LibraryImport(CfLib, StringMarshalling = StringMarshalling.Utf8)]
    private static partial IntPtr CFStringCreateWithCString(IntPtr alloc, string cStr, uint encoding);

    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories), LibraryImport(CfLib)]
    private static partial IntPtr CFDataCreate(IntPtr allocator, IntPtr bytes, nint length);

    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories), LibraryImport(CfLib)]
    private static partial nint CFDataGetLength(IntPtr theData);

    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories), LibraryImport(CfLib)]
    private static partial IntPtr CFDataGetBytePtr(IntPtr theData);

    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories), LibraryImport(CfLib)]
    private static partial void CFRelease(IntPtr cf);
}
