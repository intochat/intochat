using System.Text;
using System.Text.Json.Serialization;

namespace IntoChat.OS.Host.Preferences;

/// <summary>
/// Plane 3: Device-local native preference store for hardware, display, and shell state.
/// Never stores secrets (Plane 4) or brain-synced preferences (Plane 2).
/// </summary>
public interface IDevicePreferenceStore
{
    /// <summary>True when writes are kept in volatile RAM only (e.g. Sovereign OS ephemeral mode).</summary>
    bool IsEphemeral { get; }

    Task<string?> ReadAsync(string key, CancellationToken cancellationToken = default);

    Task WriteAsync(string key, string value, CancellationToken cancellationToken = default);

    Task DeleteAsync(string key, CancellationToken cancellationToken = default);

    Task<IReadOnlyDictionary<string, string>> ReadAllAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Cross-platform preference limits aligned with Windows MSIX <c>ApplicationData.Current.LocalSettings</c>.
/// </summary>
public static class DevicePreferenceLimits
{
    public const int MaxKeyLength = 255;
    public const int MaxValueBytes = 8192;

    public static void ValidateKey(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            throw new ArgumentException("Device preference key must not be null or whitespace.", nameof(key));
        }

        if (key.Length > MaxKeyLength)
        {
            throw new ArgumentOutOfRangeException(
                nameof(key),
                key.Length,
                $"Device preference key length ({key.Length}) exceeds the {MaxKeyLength}-character limit.");
        }
    }

    public static void ValidateValue(string value)
    {
        ArgumentNullException.ThrowIfNull(value);

        var byteCount = Encoding.UTF8.GetByteCount(value);
        if (byteCount > MaxValueBytes)
        {
            throw new ArgumentOutOfRangeException(
                nameof(value),
                byteCount,
                $"Device preference value size ({byteCount} bytes) exceeds the {MaxValueBytes}-byte limit.");
        }
    }
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(Dictionary<string, string>))]
internal sealed partial class DevicePreferenceJsonContext : JsonSerializerContext;
