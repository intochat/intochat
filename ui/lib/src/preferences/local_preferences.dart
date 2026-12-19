import 'package:shared_preferences/shared_preferences.dart';

enum PreferenceStore {
  localTheme,
  localDensity,
  localCompactSpacing,
  localReducedMotion,
}

abstract interface class LocalPreferences {
  String? read(PreferenceStore store);

  Future<void> write(PreferenceStore store, String value);
}

final class SharedPreferencesAsyncLocalPreferences implements LocalPreferences {
  SharedPreferencesAsyncLocalPreferences({
    SharedPreferencesAsync? prefs,
    this.keyPrefix = 'intochat.device.',
  }) : _prefs = prefs ?? SharedPreferencesAsync();

  final SharedPreferencesAsync _prefs;
  final String keyPrefix;
  final Map<PreferenceStore, String?> _cache = {};

  String _keyFor(PreferenceStore store) => '$keyPrefix${store.name}';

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
