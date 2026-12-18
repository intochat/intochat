using System.Collections.Concurrent;

namespace IntoChat.OS.Host.Preferences;

/// <summary>
/// Abstraction over Windows MSIX <c>ApplicationData.Current.LocalSettings.Values</c>
/// so MSIX limit enforcement and branching are 100% testable without requiring package identity.
/// </summary>
public interface IMsixLocalSettingsContainer
{
    bool TryGetValue(string key, out string? value);

    void SetValue(string key, string value);

    bool Remove(string key);

    IReadOnlyDictionary<string, string> Snapshot();
}

/// <summary>
/// In-memory container used for MSIX unit tests or when running without a WinRT projection.
/// </summary>
public sealed class InMemoryMsixLocalSettingsContainer : IMsixLocalSettingsContainer
{
    private readonly ConcurrentDictionary<string, string> _values = new(StringComparer.Ordinal);

    public bool TryGetValue(string key, out string? value) => _values.TryGetValue(key, out value);

    public void SetValue(string key, string value) => _values[key] = value;

    public bool Remove(string key) => _values.TryRemove(key, out _);

    public IReadOnlyDictionary<string, string> Snapshot()
        => new Dictionary<string, string>(_values, StringComparer.Ordinal);
}

/// <summary>
/// Windows Plane 3 device preference store.
/// Branches via <see cref="RuntimeHelper.IsMSIX"/> between MSIX <c>LocalSettings</c>
/// and unpackaged <c>%LOCALAPPDATA%\IntoChat\device-preferences.json</c>.
/// Enforces Windows <c>ApplicationData</c> limits (<c>&lt;= 255</c> chars key, <c>&lt;= 8192</c> bytes value).
/// </summary>
public sealed class WindowsDevicePreferenceStore : IDevicePreferenceStore, IDisposable
{
    public const string DefaultFileName = "device-preferences.json";

    private readonly IMsixLocalSettingsContainer? _msixContainer;
    private readonly JsonFileDevicePreferenceStore? _unpackagedStore;

    public WindowsDevicePreferenceStore(
        bool? isMsixOverride = null,
        IMsixLocalSettingsContainer? msixContainer = null,
        string? unpackagedRootDirectory = null)
    {
        IsMsix = isMsixOverride ?? RuntimeHelper.IsMSIX;

        if (IsMsix)
        {
            _msixContainer = msixContainer ?? new InMemoryMsixLocalSettingsContainer();
        }
        else
        {
            var root = ResolveUnpackagedRoot(unpackagedRootDirectory);
            UnpackagedFilePath = Path.Combine(root, DefaultFileName);
            _unpackagedStore = new JsonFileDevicePreferenceStore(UnpackagedFilePath);
        }
    }

    public bool IsMsix { get; }

    public bool IsEphemeral => false;

    public string? UnpackagedFilePath { get; }

    public Task<string?> ReadAsync(string key, CancellationToken cancellationToken = default)
    {
        DevicePreferenceLimits.ValidateKey(key);
        if (_msixContainer is not null)
        {
            return Task.FromResult(_msixContainer.TryGetValue(key, out var value) ? value : null);
        }

        return _unpackagedStore!.ReadAsync(key, cancellationToken);
    }

    public Task WriteAsync(string key, string value, CancellationToken cancellationToken = default)
    {
        DevicePreferenceLimits.ValidateKey(key);
        DevicePreferenceLimits.ValidateValue(value);
        if (_msixContainer is not null)
        {
            _msixContainer.SetValue(key, value);
            return Task.CompletedTask;
        }

        return _unpackagedStore!.WriteAsync(key, value, cancellationToken);
    }

    public Task DeleteAsync(string key, CancellationToken cancellationToken = default)
    {
        DevicePreferenceLimits.ValidateKey(key);
        if (_msixContainer is not null)
        {
            _msixContainer.Remove(key);
            return Task.CompletedTask;
        }

        return _unpackagedStore!.DeleteAsync(key, cancellationToken);
    }

    public Task<IReadOnlyDictionary<string, string>> ReadAllAsync(CancellationToken cancellationToken = default)
    {
        if (_msixContainer is not null)
        {
            return Task.FromResult(_msixContainer.Snapshot());
        }

        return _unpackagedStore!.ReadAllAsync(cancellationToken);
    }

    public static string ResolveUnpackagedRoot(string? unpackagedRootDirectory = null)
    {
        if (!string.IsNullOrWhiteSpace(unpackagedRootDirectory))
        {
            return unpackagedRootDirectory;
        }

        var localAppData = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        if (string.IsNullOrWhiteSpace(localAppData))
        {
            localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        }

        return Path.Combine(localAppData, "IntoChat");
    }

    public void Dispose() => _unpackagedStore?.Dispose();
}
