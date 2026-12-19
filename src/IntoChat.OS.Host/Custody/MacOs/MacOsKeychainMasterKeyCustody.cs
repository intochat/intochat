using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using DigitalBrain.Cryptography;
using DigitalBrain.Identity.Local.Custody;

namespace IntoChat.OS.Host.Custody.MacOs;

public interface IMacOsKeychainBackend
{
    bool TryReadSecret(string service, string account, out byte[]? secretBytes);

    void AddSecret(string service, string account, ReadOnlySpan<byte> secretBytes);
}

public sealed partial class MacOsKeychainMasterKeyCustody : IHostMasterKeyCustody
{
    public const string DefaultServiceName = "io.intochat.os.masterkey";
    public const string DefaultKeychainAccount = "master-root-v1";
    public const int RootKeyBytes = 32;

    private readonly IMacOsKeychainBackend _backend;
    private readonly string _serviceName;
    private readonly string _keychainAccount;
    private readonly Lock _gate = new();
    private byte[]? _cachedRootKey;

    [SupportedOSPlatform("macos")]
    public MacOsKeychainMasterKeyCustody(
        string serviceName = DefaultServiceName,
        string keychainAccount = DefaultKeychainAccount)
        : this(SecurityFrameworkKeychainBackend.Instance, serviceName, keychainAccount)
    {
    }

    public MacOsKeychainMasterKeyCustody(
        IMacOsKeychainBackend backend,
        string serviceName = DefaultServiceName,
        string keychainAccount = DefaultKeychainAccount)
    {
        _backend = backend ?? throw new ArgumentNullException(nameof(backend));
        ArgumentException.ThrowIfNullOrWhiteSpace(serviceName);
        ArgumentException.ThrowIfNullOrWhiteSpace(keychainAccount);
        _serviceName = serviceName;
        _keychainAccount = keychainAccount;
    }

    public MasterKeyCustodyKind Kind => MasterKeyCustodyKind.Tpm;

    [SupportedOSPlatform("macos")]
    public static bool IsAvailable() => OperatingSystem.IsMacOS();

    public byte[] Wrap(string accountId, string context, byte[] secret)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(secret);
        var accountKey = DeriveAccountMasterKey(accountId);
        try { return Aead.SealFrame(accountKey, context, secret); }
        finally { CryptographicOperations.ZeroMemory(accountKey); }
    }

    public byte[] Unwrap(string accountId, string context, byte[] wrapped)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(wrapped);
        var accountKey = DeriveAccountMasterKey(accountId);
        try { return Aead.OpenFrame(accountKey, context, wrapped); }
        finally { CryptographicOperations.ZeroMemory(accountKey); }
    }

    public byte[] LoadOrCreateRootKeyBytes()
    {
        lock (_gate)
        {
            if (_cachedRootKey is not null) { return (byte[])_cachedRootKey.Clone(); }

            if (_backend.TryReadSecret(_serviceName, _keychainAccount, out var existing) && existing is not null)
            {
                return CacheValidatedExistingKeyLocked(existing);
            }

            return CreateAndCacheRootKeyLocked();
        }
    }

    private byte[] CacheValidatedExistingKeyLocked(byte[] existing)
    {
        if (existing.Length != RootKeyBytes)
        {
            throw new CryptographicException($"macOS Keychain item '{_serviceName}/{_keychainAccount}' must be {RootKeyBytes} bytes, found {existing.Length}.");
        }

        _cachedRootKey = existing;
        return (byte[])_cachedRootKey.Clone();
    }

    private byte[] CreateAndCacheRootKeyLocked()
    {
        var created = RandomNumberGenerator.GetBytes(RootKeyBytes);
        _backend.AddSecret(_serviceName, _keychainAccount, created);
        if (_backend.TryReadSecret(_serviceName, _keychainAccount, out var readBack) && readBack is { Length: RootKeyBytes })
        {
            CryptographicOperations.ZeroMemory(created);
            _cachedRootKey = readBack;
            return (byte[])_cachedRootKey.Clone();
        }

        _cachedRootKey = created;
        return (byte[])_cachedRootKey.Clone();
    }

    private byte[] DeriveAccountMasterKey(string accountId)
    {
        var root = LoadOrCreateRootKeyBytes();
        try { return HKDF.DeriveKey(HashAlgorithmName.SHA256, root, RootKeyBytes, info: Encoding.UTF8.GetBytes($"master|{accountId}")); }
        finally { CryptographicOperations.ZeroMemory(root); }
    }

    [SupportedOSPlatform("macos")]
    private sealed partial class SecurityFrameworkKeychainBackend : IMacOsKeychainBackend
    {
        public static SecurityFrameworkKeychainBackend Instance { get; } = new();

        private const string CfLib = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
        private const string SecLib = "/System/Library/Frameworks/Security.framework/Security";
        private const int ErrSecSuccess = 0;
        private const int ErrSecDuplicateItem = -25299;
        private const int ErrSecItemNotFound = -25300;
        private const uint KcfStringEncodingUtf8 = 0x08000100;

        public bool TryReadSecret(string service, string account, out byte[]? secretBytes)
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

                return TryCopyCfData(resultRef, out secretBytes);
            }
            finally { CFRelease(query); }
        }

        private static bool TryCopyCfData(IntPtr resultRef, out byte[]? secretBytes)
        {
            secretBytes = null;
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

        public unsafe void AddSecret(string service, string account, ReadOnlySpan<byte> secretBytes)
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
            var keyCb = NativeLibrary.GetExport(cfHandle, "kCFTypeDictionaryKeyCallBacks");
            var valCb = NativeLibrary.GetExport(cfHandle, "kCFTypeDictionaryValueCallBacks");
            var dict = CFDictionaryCreateMutable(IntPtr.Zero, 8, keyCb, valCb);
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

        private static IntPtr ReadSymbol(string lib, string name) => Marshal.ReadIntPtr(NativeLibrary.GetExport(NativeLibrary.Load(lib), name));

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
}
