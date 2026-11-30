/// A preference this device keeps. Brain-wide preferences live in the brain's
/// settings (`IUserSettings`), not here.
enum PreferenceStore {
  localDisplayName,
  localTheme,
  localCompactSpacing,
  localReducedMotion,
  localDefaultModel,
}

/// The device-local preferences. The shell implements it over its device
/// store; values are strings: `on`/`off` for toggles, a choice id, or text.
/// Null means "not set".
abstract interface class LocalPreferences {
  String? read(PreferenceStore store);

  Future<void> write(PreferenceStore store, String value);
}
