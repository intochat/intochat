using System.Security.Cryptography;
using System.Text;
using DigitalBrain.Identity.Local.Custody;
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
    public void A_key_the_launcher_wrote_opens_to_the_same_string_in_the_launcher_and_the_kernel_and_is_never_rewritten()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "DPAPI is Windows-only.");
        var layout = Layout();
        var key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        WriteLauncherFormat(layout.MasterKeyPath, key);
        var before = File.ReadAllBytes(layout.MasterKeyPath);

        Assert.Equal(key, Load(layout));
        Assert.Equal(key, KernelKey(layout));
        Assert.Equal(key, DesktopMasterKey.Read(layout.MasterKeyPath));
        Assert.Equal(before, File.ReadAllBytes(layout.MasterKeyPath));
    }

    [Fact]
    public void A_launcher_key_whose_text_is_not_canonical_base64_still_opens_to_its_exact_text()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "DPAPI is Windows-only.");
        var layout = Layout();
        const string key = "an-imported-key-text-that-is-not-base64 ";
        WriteLauncherFormat(layout.MasterKeyPath, key);

        Assert.Equal(key, Load(layout));
        Assert.Equal(key, KernelKey(layout));
    }

    [Fact]
    public void A_key_the_kernel_minted_opens_to_the_same_string_in_the_launcher()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "DPAPI is Windows-only.");
        var layout = Layout();
        var minted = KernelKey(layout);
        var before = File.ReadAllBytes(layout.MasterKeyPath);

        Assert.Equal(minted, Load(layout));
        Assert.Equal(before, File.ReadAllBytes(layout.MasterKeyPath));
    }

    [Fact]
    public void A_fresh_home_mints_once_in_the_kernel_format()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "DPAPI is Windows-only.");
        var layout = Layout();
        var key = Load(layout);

        Assert.Equal(32, Convert.FromBase64String(key).Length);
        Assert.Equal(Convert.FromBase64String(key), new DpapiMachineKeyProtector().Unprotect(File.ReadAllBytes(layout.MasterKeyPath)));
        Assert.Equal(key, Load(layout));
        Assert.Equal(key, KernelKey(layout));
        Assert.Single(Directory.GetFiles(layout.SecretsDirectory));
    }

    [Fact]
    public void The_old_master_key_dpapi_is_copied_byte_for_byte_and_kept()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "DPAPI is Windows-only.");
        var layout = Layout();
        var key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        WriteLauncherFormat(layout.LegacyMasterKeyPath, key);
        var legacy = File.ReadAllBytes(layout.LegacyMasterKeyPath);

        Assert.Equal(key, Load(layout));
        Assert.Equal(legacy, File.ReadAllBytes(layout.MasterKeyPath));
        Assert.Equal(legacy, File.ReadAllBytes(layout.LegacyMasterKeyPath));
    }

    [Fact]
    public void An_unreadable_old_master_key_dpapi_is_not_copied()
    {
        var layout = Layout();
        Directory.CreateDirectory(layout.HomeDirectory);
        File.WriteAllBytes(layout.LegacyMasterKeyPath, [1, 2, 3]);

        Assert.ThrowsAny<CryptographicException>(() => Load(layout, new ThrowingProtector()));
        Assert.False(File.Exists(layout.MasterKeyPath));
        Assert.Equal([1, 2, 3], File.ReadAllBytes(layout.LegacyMasterKeyPath));
    }

    [Fact]
    public void Plain_text_and_raw_key_files_open_where_there_is_no_DPAPI()
    {
        var layout = Layout();
        var plain = new KeyFileMachineKeyProtector();
        Directory.CreateDirectory(layout.SecretsDirectory);
        File.WriteAllText(layout.MasterKeyPath, "launcher-text-key-that-is-not-base64\n");
        Assert.Equal("launcher-text-key-that-is-not-base64", Load(layout, plain));

        var raw = RandomNumberGenerator.GetBytes(32);
        File.WriteAllBytes(layout.MasterKeyPath, raw);
        Assert.Equal(Convert.ToBase64String(raw), Load(layout, plain));
    }

    [Fact]
    public void A_missing_key_beside_stored_data_refuses_and_writes_nothing()
    {
        var layout = Layout();
        Directory.CreateDirectory(Path.Combine(layout.StateDirectory, "brain"));
        File.WriteAllText(Path.Combine(layout.StateDirectory, "brain", "record.bin"), "sealed");

        var refusal = Assert.Throws<InvalidOperationException>(() => Load(layout, new KeyFileMachineKeyProtector()));

        Assert.Contains("master.key", refusal.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(layout.MasterKeyPath));
    }

    [Fact]
    public void An_existing_key_is_never_replaced_by_a_load_or_a_restore()
    {
        var layout = Layout();
        var plain = new KeyFileMachineKeyProtector();
        var key = Load(layout, plain);
        var before = File.ReadAllBytes(layout.MasterKeyPath);
        var stamp = File.GetLastWriteTimeUtc(layout.MasterKeyPath);

        Assert.Equal(key, Load(layout, plain));
        Assert.Throws<InvalidOperationException>(() => DesktopMasterKey.Restore(layout.MasterKeyPath, Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)), plain));

        Assert.Equal(before, File.ReadAllBytes(layout.MasterKeyPath));
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(layout.MasterKeyPath));
    }

    [Fact]
    public void A_restore_writes_a_key_that_reads_back_and_refuses_one_it_cannot_write_exactly()
    {
        var layout = Layout();
        var plain = new KeyFileMachineKeyProtector();
        // Without DPAPI the file holds the text as is, which reads back trimmed, so padded text cannot be written exactly.
        Assert.ThrowsAny<CryptographicException>(() => DesktopMasterKey.Restore(layout.MasterKeyPath, " padded-key-text-that-is-long-enough ", plain));
        Assert.Empty(Directory.GetFiles(layout.SecretsDirectory));

        var key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        DesktopMasterKey.Restore(layout.MasterKeyPath, key, plain);
        Assert.Equal(key, DesktopMasterKey.Read(layout.MasterKeyPath, plain));
    }

    [Fact]
    public void A_backup_of_a_key_whose_text_is_not_canonical_base64_restores_to_its_exact_text()
    {
        var plain = new KeyFileMachineKeyProtector();
        var source = Layout();
        Directory.CreateDirectory(source.SecretsDirectory);
        File.WriteAllText(source.MasterKeyPath, "not-a-32-byte-key-but-legacy-launcher-text\n");
        var backup = DesktopKeyBackup.Export(DesktopMasterKey.Read(source.MasterKeyPath, plain)!, Passphrase, iterations: 1_000);

        var target = DesktopBootstrap.ResolveLayout(Path.Combine(_root.FullName, "restored"));
        DesktopMasterKey.Restore(target.MasterKeyPath, DesktopKeyBackup.Import(backup, Passphrase), plain);

        Assert.Equal("not-a-32-byte-key-but-legacy-launcher-text", DesktopMasterKey.Read(target.MasterKeyPath, plain));
        Assert.Equal("not-a-32-byte-key-but-legacy-launcher-text", Load(target, plain));
    }

    [Theory]
    [InlineData("minted")]
    [InlineData(" an-imported-key-text-that-is-not-base64 ")]
    public void A_DPAPI_restore_opens_to_the_same_string_in_the_launcher_and_the_kernel(string kind)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "DPAPI is Windows-only.");
        var layout = Layout();
        var key = kind == "minted" ? Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)) : kind;
        var backup = DesktopKeyBackup.Export(key, Passphrase, iterations: 1_000);

        DesktopMasterKey.Restore(layout.MasterKeyPath, DesktopKeyBackup.Import(backup, Passphrase));
        var stored = File.ReadAllBytes(layout.MasterKeyPath);

        Assert.Equal(key, DesktopMasterKey.Read(layout.MasterKeyPath));
        Assert.Equal(key, Load(layout));
        Assert.Equal(key, KernelKey(layout));
        Assert.Equal(stored, File.ReadAllBytes(layout.MasterKeyPath));
        Assert.Equal([layout.MasterKeyPath], Directory.GetFiles(layout.SecretsDirectory));
    }

    [Fact]
    public void An_unreadable_DPAPI_master_key_fails_closed_and_is_left_untouched()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "DPAPI is Windows-only.");
        var layout = Layout();
        Directory.CreateDirectory(layout.SecretsDirectory);
        var foreign = RandomNumberGenerator.GetBytes(200);
        File.WriteAllBytes(layout.MasterKeyPath, foreign);
        var stamp = File.GetLastWriteTimeUtc(layout.MasterKeyPath);

        Assert.ThrowsAny<CryptographicException>(() => Load(layout));
        Assert.ThrowsAny<CryptographicException>(() => DesktopMasterKey.Read(layout.MasterKeyPath));
        Assert.Throws<InvalidOperationException>(() => DesktopMasterKey.Restore(layout.MasterKeyPath, Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))));

        Assert.Equal(foreign, File.ReadAllBytes(layout.MasterKeyPath));
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(layout.MasterKeyPath));
        Assert.Equal([layout.MasterKeyPath], Directory.GetFiles(layout.SecretsDirectory));
    }

    [Fact]
    public async Task Concurrent_starts_adopting_the_old_master_key_dpapi_all_get_its_key_and_leave_one_whole_master_key()
    {
        var layout = Layout();
        var legacyHomes = NoLegacyHomes();
        Directory.CreateDirectory(layout.HomeDirectory);
        var legacy = RandomNumberGenerator.GetBytes(32);
        File.WriteAllBytes(layout.LegacyMasterKeyPath, legacy);
        using var start = new ManualResetEventSlim();
        var starts = Enumerable.Range(0, 16)
            .Select(_ => Task.Run(() =>
            {
                start.Wait();
                return DesktopMasterKey.LoadOrCreate(layout, new KeyFileMachineKeyProtector(), legacyHomes);
            }))
            .ToArray();
        start.Set();
        var keys = await Task.WhenAll(starts);

        Assert.All(keys, key => Assert.Equal(Convert.ToBase64String(legacy), key));
        Assert.Equal(legacy, File.ReadAllBytes(layout.MasterKeyPath));
        Assert.Equal(legacy, File.ReadAllBytes(layout.LegacyMasterKeyPath));
        Assert.Equal([layout.MasterKeyPath], Directory.GetFiles(layout.SecretsDirectory));
    }

    private const string Passphrase = "a passphrase long enough";

    [Fact]
    public async Task Concurrent_first_starts_all_get_the_one_key_that_was_written()
    {
        var layout = Layout();
        var legacyHomes = NoLegacyHomes();
        using var start = new ManualResetEventSlim();
        var starts = Enumerable.Range(0, 16)
            .Select(_ => Task.Run(() =>
            {
                start.Wait();
                return DesktopMasterKey.LoadOrCreate(layout, new KeyFileMachineKeyProtector(), legacyHomes);
            }))
            .ToArray();
        start.Set();
        var keys = await Task.WhenAll(starts);

        Assert.Single(keys.Distinct(StringComparer.Ordinal));
        Assert.Equal(keys[0], Convert.ToBase64String(File.ReadAllBytes(layout.MasterKeyPath)));
        Assert.Equal([layout.MasterKeyPath], Directory.GetFiles(layout.SecretsDirectory));
    }

    private sealed class ThrowingProtector : IMachineKeyProtector
    {
        public byte[] Protect(byte[] key) => throw new CryptographicException("sealed for another user");

        public byte[] Unprotect(byte[] stored) => throw new CryptographicException("sealed for another user");
    }
}
