using System.Security.Cryptography;
using System.Text;
using DigitalBrain.Runtime.Orleans;
using Microsoft.Extensions.Configuration;

namespace IntoChat.OS.Desktop.Tests.Unit;

// <Home>/secrets/master.key has one owner, MachineKeyFile: the launcher and the kernel open every file either of them ever wrote
// to the same key string, mint once, and never replace a file that exists.
public sealed class DesktopMasterKeyFacts : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("intochat-os36-");

    public void Dispose() => _root.Delete(recursive: true);

    private DesktopLayout Layout() => DesktopBootstrap.ResolveLayout(Path.Combine(_root.FullName, "home"));

    // An empty LocalAppData, so no fact ever migrates a real legacy home of this machine.
    private string NoLegacyHomes() => Directory.CreateDirectory(Path.Combine(_root.FullName, "LocalAppData")).FullName;

    private string Load(DesktopLayout layout, IMachineKeyProtector? protector = null)
        => DesktopMasterKey.LoadOrCreate(layout, protector, NoLegacyHomes());

    private static string? KernelKey(DesktopLayout layout)
    {
        var home = StateHome.Resolve(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [RuntimeOptions.Default.HomeKey] = layout.HomeDirectory }).Build());
        return new ConfigurationBuilder().Add(new MachineKeyConfigurationSource(home, existing: null)).Build()[RuntimeOptions.Default.MasterKeyKey];
    }

    // The format the launcher wrote before OS-36: the key's base64 text, sealed by DPAPI for this user with no entropy.
    private static void WriteLauncherFormat(string path, string key)
    {
        if (!OperatingSystem.IsWindows()) { throw new PlatformNotSupportedException("DPAPI is Windows-only."); }
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, ProtectedData.Protect(Encoding.UTF8.GetBytes(key), null, DataProtectionScope.CurrentUser));
    }

    [Fact]
    public void DpapiMasterKeyInteropMintingLegacyCopyRestoreAndFailClosedHold()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "DPAPI is Windows-only.");

        // 1. Launcher format opens to same string in launcher & kernel
        var l1 = DesktopBootstrap.ResolveLayout(Path.Combine(_root.FullName, "h1"));
        var k1 = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        WriteLauncherFormat(l1.MasterKeyPath, k1);
        var before1 = File.ReadAllBytes(l1.MasterKeyPath);
        Assert.Equal((k1, k1, k1), (Load(l1), KernelKey(l1), DesktopMasterKey.Read(l1.MasterKeyPath)));
        Assert.Equal(before1, File.ReadAllBytes(l1.MasterKeyPath));

        // 2. Non-base64 launcher text opens to exact text
        var l2 = DesktopBootstrap.ResolveLayout(Path.Combine(_root.FullName, "h2"));
        const string nonB64 = "an-imported-key-text-that-is-not-base64 ";
        WriteLauncherFormat(l2.MasterKeyPath, nonB64);
        Assert.Equal((nonB64, nonB64), (Load(l2), KernelKey(l2)));

        // 3. Kernel minted key opens in launcher; fresh home mints once
        var l3 = DesktopBootstrap.ResolveLayout(Path.Combine(_root.FullName, "h3"));
        var minted = KernelKey(l3);
        Assert.Equal(minted, Load(l3));

        var l4 = DesktopBootstrap.ResolveLayout(Path.Combine(_root.FullName, "h4"));
        var freshKey = Load(l4);
        Assert.Equal(32, Convert.FromBase64String(freshKey).Length);
        Assert.Equal((freshKey, freshKey), (Load(l4), KernelKey(l4)));

        // 4. Legacy master key copied byte-for-byte
        var l5 = DesktopBootstrap.ResolveLayout(Path.Combine(_root.FullName, "h5"));
        var k5 = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        WriteLauncherFormat(l5.LegacyMasterKeyPath, k5);
        var legacyBytes = File.ReadAllBytes(l5.LegacyMasterKeyPath);
        Assert.Equal(k5, Load(l5));
        Assert.Equal(legacyBytes, File.ReadAllBytes(l5.MasterKeyPath));

        // 5. DPAPI restore for minted & non-base64 keys
        foreach (var (idx, kind) in new[] { (6, "minted"), (7, " an-imported-key-text-that-is-not-base64 ") })
        {
            var lr = DesktopBootstrap.ResolveLayout(Path.Combine(_root.FullName, $"h{idx}"));
            var kr = kind == "minted" ? Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)) : kind;
            var backup = DesktopKeyBackup.Export(kr, Passphrase, iterations: 1_000);
            DesktopMasterKey.Restore(lr.MasterKeyPath, DesktopKeyBackup.Import(backup, Passphrase));
            Assert.Equal((kr, kr, kr), (DesktopMasterKey.Read(lr.MasterKeyPath), Load(lr), KernelKey(lr)));
        }

        // 6. Unreadable DPAPI fails closed untouched
        var l8 = DesktopBootstrap.ResolveLayout(Path.Combine(_root.FullName, "h8"));
        Directory.CreateDirectory(l8.SecretsDirectory);
        var foreign = RandomNumberGenerator.GetBytes(200);
        File.WriteAllBytes(l8.MasterKeyPath, foreign);
        Assert.ThrowsAny<CryptographicException>(() => Load(l8));
        Assert.ThrowsAny<CryptographicException>(() => DesktopMasterKey.Read(l8.MasterKeyPath));
        Assert.Throws<InvalidOperationException>(() => DesktopMasterKey.Restore(l8.MasterKeyPath, Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))));
        Assert.Equal(foreign, File.ReadAllBytes(l8.MasterKeyPath));
    }

    [Fact]
    public async Task CrossPlatformKeyFileProtectorBackupRestoreAndConcurrentStartsHold()
    {
        var plain = new KeyFileMachineKeyProtector();

        // Unreadable legacy key not copied
        var lUnreadable = DesktopBootstrap.ResolveLayout(Path.Combine(_root.FullName, "p1"));
        Directory.CreateDirectory(lUnreadable.HomeDirectory);
        File.WriteAllBytes(lUnreadable.LegacyMasterKeyPath, [1, 2, 3]);
        Assert.ThrowsAny<CryptographicException>(() => Load(lUnreadable, new ThrowingProtector()));
        Assert.False(File.Exists(lUnreadable.MasterKeyPath));

        // Plain text and raw 32-byte key files
        var lPlain = DesktopBootstrap.ResolveLayout(Path.Combine(_root.FullName, "p2"));
        Directory.CreateDirectory(lPlain.SecretsDirectory);
        File.WriteAllText(lPlain.MasterKeyPath, "launcher-text-key-that-is-not-base64\n");
        Assert.Equal("launcher-text-key-that-is-not-base64", Load(lPlain, plain));
        var raw = RandomNumberGenerator.GetBytes(32);
        File.WriteAllBytes(lPlain.MasterKeyPath, raw);
        Assert.Equal(Convert.ToBase64String(raw), Load(lPlain, plain));

        // Missing key beside stored data refuses
        var lMissing = DesktopBootstrap.ResolveLayout(Path.Combine(_root.FullName, "p3"));
        Directory.CreateDirectory(Path.Combine(lMissing.StateDirectory, "brain"));
        File.WriteAllText(Path.Combine(lMissing.StateDirectory, "brain", "record.bin"), "sealed");
        Assert.Contains("master.key", Assert.Throws<InvalidOperationException>(() => Load(lMissing, plain)).Message, StringComparison.Ordinal);
        Assert.False(File.Exists(lMissing.MasterKeyPath));

        // Existing key never replaced; restore validates exactness and legacy non-base64 round-trip
        var lKeep = DesktopBootstrap.ResolveLayout(Path.Combine(_root.FullName, "p4"));
        var keptKey = Load(lKeep, plain);
        Assert.Equal(keptKey, Load(lKeep, plain));
        Assert.Throws<InvalidOperationException>(() => DesktopMasterKey.Restore(lKeep.MasterKeyPath, Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)), plain));

        var lRestore = DesktopBootstrap.ResolveLayout(Path.Combine(_root.FullName, "p5"));
        Assert.ThrowsAny<CryptographicException>(() => DesktopMasterKey.Restore(lRestore.MasterKeyPath, " padded-key-text-that-is-long-enough ", plain));
        var validRestoreKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        DesktopMasterKey.Restore(lRestore.MasterKeyPath, validRestoreKey, plain);
        Assert.Equal(validRestoreKey, DesktopMasterKey.Read(lRestore.MasterKeyPath, plain));

        var lBackupSrc = DesktopBootstrap.ResolveLayout(Path.Combine(_root.FullName, "p6"));
        Directory.CreateDirectory(lBackupSrc.SecretsDirectory);
        File.WriteAllText(lBackupSrc.MasterKeyPath, "not-a-32-byte-key-but-legacy-launcher-text\n");
        var backup = DesktopKeyBackup.Export(DesktopMasterKey.Read(lBackupSrc.MasterKeyPath, plain)!, Passphrase, iterations: 1_000);
        var lBackupDst = DesktopBootstrap.ResolveLayout(Path.Combine(_root.FullName, "p7"));
        DesktopMasterKey.Restore(lBackupDst.MasterKeyPath, DesktopKeyBackup.Import(backup, Passphrase), plain);
        Assert.Equal("not-a-32-byte-key-but-legacy-launcher-text", Load(lBackupDst, plain));

        // Concurrent legacy adoption + concurrent fresh minting
        var legacyHomes = NoLegacyHomes();
        var lConcLegacy = DesktopBootstrap.ResolveLayout(Path.Combine(_root.FullName, "p8"));
        Directory.CreateDirectory(lConcLegacy.HomeDirectory);
        var legacyRaw = RandomNumberGenerator.GetBytes(32);
        File.WriteAllBytes(lConcLegacy.LegacyMasterKeyPath, legacyRaw);
        using (var start1 = new ManualResetEventSlim())
        {
            var tasks1 = Enumerable.Range(0, 12).Select(_ => Task.Run(() => { start1.Wait(); return DesktopMasterKey.LoadOrCreate(lConcLegacy, new KeyFileMachineKeyProtector(), legacyHomes); })).ToArray();
            start1.Set();
            Assert.All(await Task.WhenAll(tasks1), k => Assert.Equal(Convert.ToBase64String(legacyRaw), k));
        }

        var lConcFresh = DesktopBootstrap.ResolveLayout(Path.Combine(_root.FullName, "p9"));
        using var start2 = new ManualResetEventSlim();
        var tasks2 = Enumerable.Range(0, 12).Select(_ => Task.Run(() => { start2.Wait(); return DesktopMasterKey.LoadOrCreate(lConcFresh, new KeyFileMachineKeyProtector(), legacyHomes); })).ToArray();
        start2.Set();
        var mintedKeys = await Task.WhenAll(tasks2);
        Assert.Single(mintedKeys.Distinct(StringComparer.Ordinal));
    }

    private const string Passphrase = "a passphrase long enough";

    private sealed class ThrowingProtector : IMachineKeyProtector
    {
        public byte[] Protect(byte[] key) => throw new CryptographicException("sealed for another user");

        public byte[] Unprotect(byte[] stored) => throw new CryptographicException("sealed for another user");
    }
}
