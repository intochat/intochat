using System.Collections.Concurrent;
using IntoChat.OS.Host.Boot;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.OS.Host.Preferences;

/// <summary>
/// Linux Desktop Plane 3 device preference store backed by <c>$XDG_CONFIG_HOME/intochat</c>
/// (falling back to <c>~/.config/intochat</c>).
/// </summary>
public sealed class LinuxXdgDevicePreferenceStore : IDevicePreferenceStore, IDisposable
{
    public const string DefaultFileName = "device-preferences.json";
    private readonly JsonFileDevicePreferenceStore _inner;

    public LinuxXdgDevicePreferenceStore(
        string? xdgConfigHomeOverride = null,
        string? homeDirectoryOverride = null)
    {
        var configDir = ResolveConfigDirectory(xdgConfigHomeOverride, homeDirectoryOverride);
        FilePath = Path.Combine(configDir, DefaultFileName);
        _inner = new JsonFileDevicePreferenceStore(FilePath);
    }

    public string FilePath { get; }

    public bool IsEphemeral => false;

    public static string ResolveConfigDirectory(
        string? xdgConfigHomeOverride = null,
        string? homeDirectoryOverride = null)
    {
        var xdg = xdgConfigHomeOverride ?? Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        if (!string.IsNullOrWhiteSpace(xdg))
        {
            return Path.Combine(xdg, "intochat");
        }

        var home = homeDirectoryOverride
            ?? Environment.GetEnvironmentVariable("HOME")
            ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(home, ".config", "intochat");
    }

    public Task<string?> ReadAsync(string key, CancellationToken cancellationToken = default)
        => _inner.ReadAsync(key, cancellationToken);

    public Task WriteAsync(string key, string value, CancellationToken cancellationToken = default)
        => _inner.WriteAsync(key, value, cancellationToken);

    public Task DeleteAsync(string key, CancellationToken cancellationToken = default)
        => _inner.DeleteAsync(key, cancellationToken);

    public Task<IReadOnlyDictionary<string, string>> ReadAllAsync(CancellationToken cancellationToken = default)
        => _inner.ReadAllAsync(cancellationToken);

    public void Dispose() => _inner.Dispose();
}

/// <summary>
/// macOS Plane 3 device preference store backed by <c>~/Library/Preferences</c>
/// (aligned with <c>NSUserDefaults</c> unencrypted preference domain; never stores secrets).
/// </summary>
public sealed class MacOsDevicePreferenceStore : IDevicePreferenceStore, IDisposable
{
    public const string DefaultDomainFileName = "io.intochat.os.preferences.json";
    private readonly JsonFileDevicePreferenceStore _inner;

    public MacOsDevicePreferenceStore(string? homeDirectoryOverride = null)
    {
        var prefsDir = ResolvePreferencesDirectory(homeDirectoryOverride);
        FilePath = Path.Combine(prefsDir, DefaultDomainFileName);
        _inner = new JsonFileDevicePreferenceStore(FilePath);
    }

    public string FilePath { get; }

    public bool IsEphemeral => false;

    public static string ResolvePreferencesDirectory(string? homeDirectoryOverride = null)
    {
        var home = homeDirectoryOverride
            ?? Environment.GetEnvironmentVariable("HOME")
            ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(home, "Library", "Preferences");
    }

    public Task<string?> ReadAsync(string key, CancellationToken cancellationToken = default)
        => _inner.ReadAsync(key, cancellationToken);

    public Task WriteAsync(string key, string value, CancellationToken cancellationToken = default)
        => _inner.WriteAsync(key, value, cancellationToken);

    public Task DeleteAsync(string key, CancellationToken cancellationToken = default)
        => _inner.DeleteAsync(key, cancellationToken);

    public Task<IReadOnlyDictionary<string, string>> ReadAllAsync(CancellationToken cancellationToken = default)
        => _inner.ReadAllAsync(cancellationToken);

    public void Dispose() => _inner.Dispose();
}

/// <summary>
/// Sovereign OS Plane 3 device preference store:
/// reads system defaults from read-only <c>/etc/intochat</c> and stores mutable overrides in
/// <c>/var/lib/intochat</c>. When <see cref="SovereignBootMode.Ephemeral"/> (<c>intochat.mode=ephemeral</c>)
/// is active, all mutations stay strictly in RAM and never touch <c>/var/lib/intochat</c>.
/// </summary>
public sealed class SovereignOsDevicePreferenceStore : IDevicePreferenceStore, IDisposable
{
    public const string DefaultSystemDirectory = "/etc/intochat";
    public const string DefaultMutableDirectory = "/var/lib/intochat";
    public const string DefaultFileName = "device-preferences.json";

    private readonly string _systemFilePath;
    private readonly JsonFileDevicePreferenceStore? _mutableStore;
    private readonly ConcurrentDictionary<string, string>? _ephemeralOverrides;
    private readonly ConcurrentDictionary<string, byte>? _ephemeralDeletes;

    public SovereignOsDevicePreferenceStore(
        SovereignBootMode bootMode = SovereignBootMode.Installed,
        string? systemDirectory = null,
        string? mutableDirectory = null)
    {
        BootMode = bootMode;
        IsEphemeral = bootMode == SovereignBootMode.Ephemeral;

        var sysDir = string.IsNullOrWhiteSpace(systemDirectory) ? DefaultSystemDirectory : systemDirectory;
        var varDir = string.IsNullOrWhiteSpace(mutableDirectory) ? DefaultMutableDirectory : mutableDirectory;

        _systemFilePath = Path.Combine(sysDir, DefaultFileName);
        MutableFilePath = Path.Combine(varDir, DefaultFileName);

        if (IsEphemeral)
        {
            _ephemeralOverrides = new ConcurrentDictionary<string, string>(StringComparer.Ordinal);
            _ephemeralDeletes = new ConcurrentDictionary<string, byte>(StringComparer.Ordinal);
        }
        else
        {
            _mutableStore = new JsonFileDevicePreferenceStore(MutableFilePath);
        }
    }

    public SovereignBootMode BootMode { get; }

    public bool IsEphemeral { get; }

    public string SystemFilePath => _systemFilePath;

    public string MutableFilePath { get; }

    public async Task<string?> ReadAsync(string key, CancellationToken cancellationToken = default)
    {
        DevicePreferenceLimits.ValidateKey(key);

        if (IsEphemeral)
        {
            if (_ephemeralDeletes!.ContainsKey(key))
            {
                return null;
            }

            if (_ephemeralOverrides!.TryGetValue(key, out var ramValue))
            {
                return ramValue;
            }
        }
        else
        {
            var mutableValue = await _mutableStore!.ReadAsync(key, cancellationToken).ConfigureAwait(false);
            if (mutableValue is not null)
            {
                return mutableValue;
            }
        }

        var defaults = await JsonFileDevicePreferenceStore
            .ReadFileOrEmptyAsync(_systemFilePath, cancellationToken)
            .ConfigureAwait(false);
        return defaults.TryGetValue(key, out var systemValue) ? systemValue : null;
    }

    public Task WriteAsync(string key, string value, CancellationToken cancellationToken = default)
    {
        DevicePreferenceLimits.ValidateKey(key);
        DevicePreferenceLimits.ValidateValue(value);

        if (IsEphemeral)
        {
            _ephemeralDeletes!.TryRemove(key, out _);
            _ephemeralOverrides![key] = value;
            return Task.CompletedTask;
        }

        return _mutableStore!.WriteAsync(key, value, cancellationToken);
    }

    public Task DeleteAsync(string key, CancellationToken cancellationToken = default)
    {
        DevicePreferenceLimits.ValidateKey(key);

        if (IsEphemeral)
        {
            _ephemeralOverrides!.TryRemove(key, out _);
            _ephemeralDeletes![key] = 0;
            return Task.CompletedTask;
        }

        return _mutableStore!.DeleteAsync(key, cancellationToken);
    }

    public async Task<IReadOnlyDictionary<string, string>> ReadAllAsync(CancellationToken cancellationToken = default)
    {
        var merged = await JsonFileDevicePreferenceStore
            .ReadFileOrEmptyAsync(_systemFilePath, cancellationToken)
            .ConfigureAwait(false);

        if (IsEphemeral)
        {
            foreach (var deleted in _ephemeralDeletes!.Keys)
            {
                merged.Remove(deleted);
            }

            foreach (var kv in _ephemeralOverrides!)
            {
                merged[kv.Key] = kv.Value;
            }

            return merged;
        }

        var overrides = await _mutableStore!.ReadAllAsync(cancellationToken).ConfigureAwait(false);
        foreach (var kv in overrides)
        {
            merged[kv.Key] = kv.Value;
        }

        return merged;
    }

    public void Dispose() => _mutableStore?.Dispose();
}

/// <summary>
/// Selects and registers the native Plane 3 <see cref="IDevicePreferenceStore"/> for the current host platform.
/// </summary>
public static class DevicePreferenceStoreFactory
{
    public static IDevicePreferenceStore CreateDefault(SovereignBootMode? sovereignBootMode = null)
    {
        if (sovereignBootMode is { } mode && mode != SovereignBootMode.DesktopHost)
        {
            return new SovereignOsDevicePreferenceStore(mode);
        }

        var envMode = Environment.GetEnvironmentVariable("INTOCHAT_MODE");
        if (!string.IsNullOrWhiteSpace(envMode)
            && SovereignBootModes.TryParse(envMode, out var parsedMode)
            && parsedMode != SovereignBootMode.DesktopHost)
        {
            return new SovereignOsDevicePreferenceStore(parsedMode);
        }

        if (OperatingSystem.IsWindows())
        {
            return new WindowsDevicePreferenceStore();
        }

        if (OperatingSystem.IsMacOS())
        {
            return new MacOsDevicePreferenceStore();
        }

        return new LinuxXdgDevicePreferenceStore();
    }

    public static IServiceCollection AddDevicePreferenceStore(
        this IServiceCollection services,
        SovereignBootMode? sovereignBootMode = null)
    {
        services.TryAddSingleton(_ => CreateDefault(sovereignBootMode));
        return services;
    }
}
