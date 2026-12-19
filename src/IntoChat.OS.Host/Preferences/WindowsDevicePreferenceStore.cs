using System.Collections.Concurrent;

namespace IntoChat.OS.Host.Preferences;

public interface IMsixLocalSettingsContainer
{
    bool TryGetValue(string key, out string? value);

    void SetValue(string key, string value);

    bool Remove(string key);

    IReadOnlyDictionary<string, string> Snapshot();
}

public sealed class InMemoryMsixLocalSettingsContainer : IMsixLocalSettingsContainer
{
    private readonly ConcurrentDictionary<string, string> _values = new(StringComparer.Ordinal);

    public bool TryGetValue(string key, out string? value) => _values.TryGetValue(key, out value);

    public void SetValue(string key, string value) => _values[key] = value;

    public bool Remove(string key) => _values.TryRemove(key, out _);

    public IReadOnlyDictionary<string, string> Snapshot()
        => new Dictionary<string, string>(_values, StringComparer.Ordinal);
}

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
