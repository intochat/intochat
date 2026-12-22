using System.Text.Json;

namespace IntoChat.OS.Host.Preferences;

internal sealed class JsonFileDevicePreferenceStore : IDevicePreferenceStore, IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    public JsonFileDevicePreferenceStore(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new ArgumentException("Preferences file path must not be empty.", nameof(filePath));
        }

        FilePath = filePath;
    }

    public string FilePath { get; }

    public bool IsEphemeral => false;

    public async Task<string?> ReadAsync(string key, CancellationToken cancellationToken = default)
    {
        DevicePreferenceLimits.ValidateKey(key);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var map = await LoadUnsafeAsync(cancellationToken).ConfigureAwait(false);
            return map.TryGetValue(key, out var value) ? value : null;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task WriteAsync(string key, string value, CancellationToken cancellationToken = default)
    {
        DevicePreferenceLimits.ValidateKey(key);
        DevicePreferenceLimits.ValidateValue(value);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var map = await LoadUnsafeAsync(cancellationToken).ConfigureAwait(false);
            map[key] = value;
            await SaveUnsafeAsync(map, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task DeleteAsync(string key, CancellationToken cancellationToken = default)
    {
        DevicePreferenceLimits.ValidateKey(key);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var map = await LoadUnsafeAsync(cancellationToken).ConfigureAwait(false);
            if (map.Remove(key))
            {
                await SaveUnsafeAsync(map, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyDictionary<string, string>> ReadAllAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await LoadUnsafeAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    internal static async Task<Dictionary<string, string>> ReadFileOrEmptyAsync(
        string filePath,
        CancellationToken cancellationToken)
    {
        if (!File.Exists(filePath))
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }

        try
        {
            await using var stream = File.OpenRead(filePath);
            var parsed = await JsonSerializer.DeserializeAsync(
                stream,
                DevicePreferenceJsonContext.Default.DictionaryStringString,
                cancellationToken).ConfigureAwait(false);

            return parsed is null
                ? new Dictionary<string, string>(StringComparer.Ordinal)
                : new Dictionary<string, string>(parsed, StringComparer.Ordinal);
        }
        catch (JsonException)
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }
    }

    private Task<Dictionary<string, string>> LoadUnsafeAsync(CancellationToken cancellationToken)
        => ReadFileOrEmptyAsync(FilePath, cancellationToken);

    private async Task SaveUnsafeAsync(Dictionary<string, string> map, CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrEmpty(directory))
        {
            System.IO.Directory.CreateDirectory(directory);
        }

        var tempPath = $"{FilePath}.{Guid.NewGuid():N}.tmp";
        try
        {
            await WriteTempFileAsync(tempPath, map, cancellationToken).ConfigureAwait(false);
            File.Move(tempPath, FilePath, overwrite: true);
        }
        finally
        {
            TryDeleteTempFile(tempPath);
        }
    }

    private static async Task WriteTempFileAsync(
        string tempPath,
        Dictionary<string, string> map,
        CancellationToken cancellationToken)
    {
        await using var stream = File.Create(tempPath);
        await JsonSerializer.SerializeAsync(
            stream,
            map,
            DevicePreferenceJsonContext.Default.DictionaryStringString,
            cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    private static bool TryDeleteTempFile(string tempPath)
    {
        if (!File.Exists(tempPath))
        {
            return false;
        }

        try
        {
            File.Delete(tempPath);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
    }

    public void Dispose() => _gate.Dispose();
}
