namespace IntoChat.OS.Modules.Apps;

/// <summary>
/// Plane 3 device-local preference store contract (per-device hardware/display/shell state such as
/// density, motion, radius, desktop tone, bar layout, and window bounds).
/// Strictly separated from Plane 2 brain-synced <see cref="IUserSettings"/> and Plane 4 secrets/authority.
/// </summary>
public interface IDevicePreferenceStore
{
    Task<string?> GetAsync(string key, CancellationToken cancellationToken = default);

    Task SetAsync(string key, string value, CancellationToken cancellationToken = default);

    Task RemoveAsync(string key, CancellationToken cancellationToken = default);

    Task<IReadOnlyDictionary<string, string>> ReadAllAsync(CancellationToken cancellationToken = default);
}
