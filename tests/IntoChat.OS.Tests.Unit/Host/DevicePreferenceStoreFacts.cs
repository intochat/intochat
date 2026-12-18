using IntoChat.OS.Host.Boot;
using IntoChat.OS.Host.Preferences;

namespace IntoChat.OS.Tests.Unit.Host;

public sealed class DevicePreferenceStoreFacts : IDisposable
{
    private readonly string _tempRoot;

    public DevicePreferenceStoreFacts()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"intochat-device-prefs-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }

    [Fact]
    public async Task Windows_msix_store_round_trips_and_enforces_limits()
    {
        var ct = TestContext.Current.CancellationToken;
        var container = new InMemoryMsixLocalSettingsContainer();
        using var store = new WindowsDevicePreferenceStore(isMsixOverride: true, msixContainer: container);

        Assert.True(store.IsMsix);
        Assert.False(store.IsEphemeral);

        var maxKey = new string('k', DevicePreferenceLimits.MaxKeyLength);
        var maxVal = new string('v', DevicePreferenceLimits.MaxValueBytes);

        await store.WriteAsync(maxKey, maxVal, ct);
        Assert.Equal(maxVal, await store.ReadAsync(maxKey, ct));

        var all = await store.ReadAllAsync(ct);
        Assert.Single(all);
        Assert.Equal(maxVal, all[maxKey]);

        await store.DeleteAsync(maxKey, ct);
        Assert.Null(await store.ReadAsync(maxKey, ct));

        var tooLongKey = new string('k', DevicePreferenceLimits.MaxKeyLength + 1);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => store.WriteAsync(tooLongKey, "ok", ct));

        var tooLargeVal = new string('v', DevicePreferenceLimits.MaxValueBytes + 1);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => store.WriteAsync("density", tooLargeVal, ct));

        // Multi-byte UTF-8 value exceeding 8192 bytes even though char length < 8192.
        var multiByteTooLarge = new string('é', (DevicePreferenceLimits.MaxValueBytes / 2) + 1);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => store.WriteAsync("density", multiByteTooLarge, ct));
    }

    [Fact]
    public async Task Windows_unpackaged_store_persists_aot_json_and_enforces_limits()
    {
        var ct = TestContext.Current.CancellationToken;
        var root = Path.Combine(_tempRoot, "win-unpackaged");
        using var store = new WindowsDevicePreferenceStore(isMsixOverride: false, unpackagedRootDirectory: root);

        Assert.False(store.IsMsix);
        Assert.Equal(Path.Combine(root, WindowsDevicePreferenceStore.DefaultFileName), store.UnpackagedFilePath);

        await store.WriteAsync("ui.density", "compact", ct);
        await store.WriteAsync("desktop.tone", "peat", ct);

        Assert.True(File.Exists(store.UnpackagedFilePath));
        Assert.Equal("compact", await store.ReadAsync("ui.density", ct));
        Assert.Equal("peat", await store.ReadAsync("desktop.tone", ct));

        // Re-open from disk to verify persistence.
        using var reopened = new WindowsDevicePreferenceStore(isMsixOverride: false, unpackagedRootDirectory: root);
        Assert.Equal("compact", await reopened.ReadAsync("ui.density", ct));

        await reopened.DeleteAsync("desktop.tone", ct);
        Assert.Null(await reopened.ReadAsync("desktop.tone", ct));

        var tooLongKey = new string('x', DevicePreferenceLimits.MaxKeyLength + 1);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => reopened.WriteAsync(tooLongKey, "1", ct));
    }

    [Fact]
    public async Task Linux_xdg_store_uses_xdg_config_home_and_falls_back_to_dot_config()
    {
        var ct = TestContext.Current.CancellationToken;
        var xdgRoot = Path.Combine(_tempRoot, "xdg");
        var homeRoot = Path.Combine(_tempRoot, "home");

        Assert.Equal(
            Path.Combine(xdgRoot, "intochat"),
            LinuxXdgDevicePreferenceStore.ResolveConfigDirectory(xdgConfigHomeOverride: xdgRoot, homeDirectoryOverride: homeRoot));

        Assert.Equal(
            Path.Combine(homeRoot, ".config", "intochat"),
            LinuxXdgDevicePreferenceStore.ResolveConfigDirectory(xdgConfigHomeOverride: "", homeDirectoryOverride: homeRoot));

        using var store = new LinuxXdgDevicePreferenceStore(xdgConfigHomeOverride: xdgRoot);
        await store.WriteAsync("ui.density", "spacious", ct);
        Assert.Equal("spacious", await store.ReadAsync("ui.density", ct));
        Assert.StartsWith(Path.Combine(xdgRoot, "intochat"), store.FilePath, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Macos_store_resolves_library_preferences_and_round_trips()
    {
        var ct = TestContext.Current.CancellationToken;
        var homeRoot = Path.Combine(_tempRoot, "macos-home");
        using var store = new MacOsDevicePreferenceStore(homeDirectoryOverride: homeRoot);

        Assert.Equal(
            Path.Combine(homeRoot, "Library", "Preferences", MacOsDevicePreferenceStore.DefaultDomainFileName),
            store.FilePath);

        await store.WriteAsync("desktop.barLayout", "full", ct);
        Assert.Equal("full", await store.ReadAsync("desktop.barLayout", ct));
    }

    [Fact]
    public async Task Sovereign_installed_store_merges_readonly_etc_and_mutable_var_lib()
    {
        var ct = TestContext.Current.CancellationToken;
        var etcDir = Path.Combine(_tempRoot, "etc-intochat");
        var varDir = Path.Combine(_tempRoot, "var-lib-intochat");
        Directory.CreateDirectory(etcDir);

        // Seed read-only system defaults in /etc/intochat
        var etcFile = Path.Combine(etcDir, SovereignOsDevicePreferenceStore.DefaultFileName);
        await File.WriteAllTextAsync(etcFile, "{\"ui.density\":\"comfortable\",\"desktop.tone\":\"cream\"}", ct);

        using var store = new SovereignOsDevicePreferenceStore(
            SovereignBootMode.Installed,
            systemDirectory: etcDir,
            mutableDirectory: varDir);

        Assert.False(store.IsEphemeral);
        Assert.Equal("comfortable", await store.ReadAsync("ui.density", ct));
        Assert.Equal("cream", await store.ReadAsync("desktop.tone", ct));

        // Override writes only to /var/lib/intochat, never mutating /etc/intochat.
        await store.WriteAsync("ui.density", "compact", ct);
        Assert.Equal("compact", await store.ReadAsync("ui.density", ct));
        Assert.True(File.Exists(store.MutableFilePath));
        Assert.Contains("comfortable", await File.ReadAllTextAsync(etcFile, ct), StringComparison.Ordinal);

        var all = await store.ReadAllAsync(ct);
        Assert.Equal("compact", all["ui.density"]);
        Assert.Equal("cream", all["desktop.tone"]);
    }

    [Fact]
    public async Task Sovereign_ephemeral_store_keeps_writes_in_ram_only()
    {
        var ct = TestContext.Current.CancellationToken;
        var etcDir = Path.Combine(_tempRoot, "etc-ephemeral");
        var varDir = Path.Combine(_tempRoot, "var-ephemeral");
        Directory.CreateDirectory(etcDir);

        var etcFile = Path.Combine(etcDir, SovereignOsDevicePreferenceStore.DefaultFileName);
        await File.WriteAllTextAsync(etcFile, "{\"ui.density\":\"comfortable\"}", ct);

        using var store = new SovereignOsDevicePreferenceStore(
            SovereignBootMode.Ephemeral,
            systemDirectory: etcDir,
            mutableDirectory: varDir);

        Assert.True(store.IsEphemeral);
        Assert.Equal("comfortable", await store.ReadAsync("ui.density", ct));

        await store.WriteAsync("ui.density", "spacious", ct);
        await store.WriteAsync("session.flag", "1", ct);
        Assert.Equal("spacious", await store.ReadAsync("ui.density", ct));
        Assert.Equal("1", await store.ReadAsync("session.flag", ct));

        // Must never create /var/lib/intochat in ephemeral mode.
        Assert.False(Directory.Exists(varDir));
        Assert.False(File.Exists(store.MutableFilePath));

        await store.DeleteAsync("ui.density", ct);
        Assert.Null(await store.ReadAsync("ui.density", ct));
    }
}
