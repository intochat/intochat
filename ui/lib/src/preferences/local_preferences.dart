import 'package:shared_preferences/shared_preferences.dart';

/// A preference this device keeps. Brain-wide preferences live in the brain's
/// settings (`IUserSettings`), not here.
enum PreferenceStore {
  localTheme,
  localDensity,
  localCompactSpacing,
  localReducedMotion,
}

/// The device-local preferences. The shell implements it over its device
/// store; values are strings: `on`/`off` for toggles, a choice id, or text.
/// Null means "not set".
abstract interface class LocalPreferences {
  String? read(PreferenceStore store);

  Future<void> write(PreferenceStore store, String value);
}

/// Plane 3 device-local preferences backed by [SharedPreferencesAsync].
/// Hydrates an in-memory cache via [load] so synchronous [read] remains fast
/// while all writes persist asynchronously to the platform native store.
final class SharedPreferencesAsyncLocalPreferences implements LocalPreferences {
  SharedPreferencesAsyncLocalPreferences({
    SharedPreferencesAsync? prefs,
    this.keyPrefix = 'intochat.device.',
  }) : _prefs = prefs ?? SharedPreferencesAsync();

  final SharedPreferencesAsync _prefs;
  final String keyPrefix;
  final Map<PreferenceStore, String?> _cache = {};

  String _keyFor(PreferenceStore store) => '$keyPrefix${store.name}';

  /// Loads all [PreferenceStore] values from [SharedPreferencesAsync] into cache.
  Future<void> load() async {
    for (final store in PreferenceStore.values) {
      _cache[store] = await _prefs.getString(_keyFor(store));
    }
  }

  @override
  String? read(PreferenceStore store) => _cache[store];

  Future<String?> readAsync(PreferenceStore store) async {
    final value = await _prefs.getString(_keyFor(store));
    _cache[store] = value;
    return value;
  }

  @override
  Future<void> write(PreferenceStore store, String value) async {
    _cache[store] = value;
    await _prefs.setString(_keyFor(store), value);
  }

  Future<void> remove(PreferenceStore store) async {
    _cache.remove(store);
    await _prefs.remove(_keyFor(store));
  }
}
