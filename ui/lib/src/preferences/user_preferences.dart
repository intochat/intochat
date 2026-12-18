import 'package:flutter/material.dart';
import 'package:shared_preferences/shared_preferences.dart';

import '../theme/tokens/ui_tokens.dart'
    show BarLayout, DesktopTone, IcStylePreset;

/// Single source of truth for brain-synced user preferences in Flutter.
/// Replaces the 8 bespoke `onRemote*` callbacks and 11 `_synced*` / `_remote*`
/// fields previously duplicated across `BrainSessionController` and `WorkspaceApp`.
@immutable
class UserPreferences {
  const UserPreferences({
    this.displayName,
    this.themeMode = ThemeMode.system,
    this.stylePreset = IcStylePreset.warmPaper,
    this.barLayout = BarLayout.floatingGlass,
    this.desktopTone = DesktopTone.cream,
    this.showBarNotifications = true,
    this.showBarCompute = true,
    this.showBarClock = true,
    this.composerSubmitLabel,
    this.accent,
    this.density,
    this.radius,
    this.motion,
  });

  static const UserPreferences defaults = UserPreferences();

  final String? displayName;
  final ThemeMode themeMode;
  final IcStylePreset stylePreset;
  final BarLayout barLayout;
  final DesktopTone desktopTone;
  final bool showBarNotifications;
  final bool showBarCompute;
  final bool showBarClock;
  final String? composerSubmitLabel;
  final String? accent;
  final String? density;
  final String? radius;
  final String? motion;

  UserPreferences copyWith({
    String? displayName,
    ThemeMode? themeMode,
    IcStylePreset? stylePreset,
    BarLayout? barLayout,
    DesktopTone? desktopTone,
    bool? showBarNotifications,
    bool? showBarCompute,
    bool? showBarClock,
    String? composerSubmitLabel,
    bool clearComposerSubmitLabel = false,
    String? accent,
    String? density,
    String? radius,
    String? motion,
  }) {
    return UserPreferences(
      displayName: displayName ?? this.displayName,
      themeMode: themeMode ?? this.themeMode,
      stylePreset: stylePreset ?? this.stylePreset,
      barLayout: barLayout ?? this.barLayout,
      desktopTone: desktopTone ?? this.desktopTone,
      showBarNotifications: showBarNotifications ?? this.showBarNotifications,
      showBarCompute: showBarCompute ?? this.showBarCompute,
      showBarClock: showBarClock ?? this.showBarClock,
      composerSubmitLabel: clearComposerSubmitLabel
          ? null
          : (composerSubmitLabel ?? this.composerSubmitLabel),
      accent: accent ?? this.accent,
      density: density ?? this.density,
      radius: radius ?? this.radius,
      motion: motion ?? this.motion,
    );
  }

  /// Projects a raw `os.settings` (`UserSettingsState`) JSON map into a typed [UserPreferences].
  static UserPreferences fromRemoteJson(
    Map<String, dynamic> json, {
    UserPreferences fallback = defaults,
  }) {
    final vars = <String, String>{};
    final rawVars = json['variables'];
    if (rawVars is List) {
      for (final entry in rawVars) {
        if (entry is Map) {
          final key = (entry['key'] as String?)?.trim();
          final value = (entry['value'] as String?)?.trim();
          if (key != null && key.isNotEmpty && value != null) {
            vars[key.toLowerCase()] = value;
          }
        }
      }
    }

    bool parseBool(String key, bool current) {
      final raw = vars[key]?.toLowerCase();
      if (raw == null || raw.isEmpty) return current;
      return switch (raw) {
        'true' || '1' || 'on' || 'yes' => true,
        'false' || '0' || 'off' || 'no' => false,
        _ => current,
      };
    }

    final rawName = (json['displayName'] as String?)?.trim();
    final rawMode = (json['themeMode'] as String?)?.trim().toLowerCase();
    final rawPreset = (json['stylePreset'] as String?)?.trim().toLowerCase();
    final rawLayout = (json['barLayout'] as String?)?.trim().toLowerCase();
    final rawTone = (json['desktopTone'] as String?)?.trim().toLowerCase();
    final rawProjectedLabel = (json['composerSubmitLabel'] as String?)?.trim();
    final rawVarLabel = vars['ui.composer.submit-label']?.trim();
    final resolvedSubmitLabel =
        (rawProjectedLabel != null && rawProjectedLabel.isNotEmpty)
        ? rawProjectedLabel
        : ((rawVarLabel != null && rawVarLabel.isNotEmpty)
              ? rawVarLabel
              : (parseBool('settings.toggle.xqc-mode', false)
                    ? 'Start Megacoocking'
                    : null));

    return fallback.copyWith(
      displayName: (rawName != null && rawName.isNotEmpty && rawName != 'User')
          ? rawName
          : fallback.displayName,
      themeMode: rawMode != null && rawMode.isNotEmpty
          ? _parseThemeMode(rawMode)
          : fallback.themeMode,
      stylePreset: rawPreset != null && rawPreset.isNotEmpty
          ? (_parseStylePreset(rawPreset) ?? fallback.stylePreset)
          : fallback.stylePreset,
      barLayout: rawLayout != null && rawLayout.isNotEmpty
          ? BarLayout.fromId(rawLayout)
          : fallback.barLayout,
      desktopTone: rawTone != null && rawTone.isNotEmpty
          ? _parseDesktopTone(rawTone)
          : fallback.desktopTone,
      showBarNotifications: parseBool(
        'settings.toggle.bar-notifications',
        fallback.showBarNotifications,
      ),
      showBarCompute: parseBool(
        'settings.toggle.bar-compute',
        fallback.showBarCompute,
      ),
      showBarClock: parseBool(
        'settings.toggle.bar-clock',
        fallback.showBarClock,
      ),
      composerSubmitLabel: resolvedSubmitLabel,
      clearComposerSubmitLabel: resolvedSubmitLabel == null,
      accent: vars['ui.accent'] ?? fallback.accent,
      density: vars['ui.density'] ?? fallback.density,
      radius: vars['ui.radius'] ?? fallback.radius,
      motion: vars['ui.motion'] ?? fallback.motion,
    );
  }

  static ThemeMode _parseThemeMode(String raw) => switch (raw) {
    'light' => ThemeMode.light,
    'dark' => ThemeMode.dark,
    _ => ThemeMode.system,
  };

  static IcStylePreset? _parseStylePreset(String raw) => switch (raw) {
    'fluent-acrylic' => IcStylePreset.fluentAcrylic,
    'spatial-glass' => IcStylePreset.spatialGlass,
    'cyber-synaptic' => IcStylePreset.cyberSynaptic,
    'warm-paper' => IcStylePreset.warmPaper,
    'fluent-warm-mica' => IcStylePreset.fluentWarmMica,
    'linear-carbon' => IcStylePreset.linearCarbon,
    'nordic-tactical' => IcStylePreset.nordicTactical,
    _ => null,
  };

  static DesktopTone _parseDesktopTone(String raw) => switch (raw) {
    'sand' => DesktopTone.sand,
    'peat' => DesktopTone.peat,
    'ink' => DesktopTone.ink,
    _ => DesktopTone.cream,
  };

  @override
  bool operator ==(Object other) =>
      other is UserPreferences &&
      other.displayName == displayName &&
      other.themeMode == themeMode &&
      other.stylePreset == stylePreset &&
      other.barLayout == barLayout &&
      other.desktopTone == desktopTone &&
      other.showBarNotifications == showBarNotifications &&
      other.showBarCompute == showBarCompute &&
      other.showBarClock == showBarClock &&
      other.composerSubmitLabel == composerSubmitLabel &&
      other.accent == accent &&
      other.density == density &&
      other.radius == radius &&
      other.motion == motion;

  @override
  int get hashCode => Object.hash(
    displayName,
    themeMode,
    stylePreset,
    barLayout,
    desktopTone,
    showBarNotifications,
    showBarCompute,
    showBarClock,
    composerSubmitLabel,
    accent,
    density,
    radius,
    motion,
  );
}

/// Typed `ChangeNotifier` store for `os.settings` + Plane 3 device-local
/// preferences in Flutter, persisted via [SharedPreferencesAsync].
class UserPreferencesStore extends ChangeNotifier {
  UserPreferencesStore({SharedPreferencesAsync? prefs})
    : _prefs = prefs ?? SharedPreferencesAsync();

  static const String _keyDensity = 'intochat.device.density';
  static const String _keyBarLayout = 'intochat.device.barLayout';
  static const String _keyDesktopTone = 'intochat.device.desktopTone';
  static const String _keyMotion = 'intochat.device.motion';

  final SharedPreferencesAsync _prefs;
  UserPreferences _value = UserPreferences.defaults;
  UserPreferences get value => _value;

  /// Hydrates Plane 3 device-local preferences from [SharedPreferencesAsync].
  Future<void> hydrateFromDeviceStore() async {
    final density = await _prefs.getString(_keyDensity);
    final rawLayout = await _prefs.getString(_keyBarLayout);
    final rawTone = await _prefs.getString(_keyDesktopTone);
    final motion = await _prefs.getString(_keyMotion);

    final next = _value.copyWith(
      density: (density != null && density.isNotEmpty) ? density : null,
      barLayout: (rawLayout != null && rawLayout.isNotEmpty)
          ? BarLayout.fromId(rawLayout)
          : null,
      desktopTone: (rawTone != null && rawTone.isNotEmpty)
          ? UserPreferences._parseDesktopTone(rawTone)
          : null,
      motion: (motion != null && motion.isNotEmpty) ? motion : null,
    );
    if (next == _value) return;
    _value = next;
    notifyListeners();
  }

  /// Persists Plane 3 device-local preferences to [SharedPreferencesAsync].
  Future<void> persistToDeviceStore() async {
    if (_value.density != null) {
      await _prefs.setString(_keyDensity, _value.density!);
    }
    await _prefs.setString(_keyBarLayout, _value.barLayout.id);
    await _prefs.setString(_keyDesktopTone, _value.desktopTone.name);
    if (_value.motion != null) {
      await _prefs.setString(_keyMotion, _value.motion!);
    }
  }

  void applyRemoteJson(Map<String, dynamic> json) {
    final next = UserPreferences.fromRemoteJson(json, fallback: _value);
    if (next == _value) return;
    _value = next;
    notifyListeners();
  }

  void updateOptimistic(UserPreferences Function(UserPreferences current) fn) {
    final next = fn(_value);
    if (next == _value) return;
    _value = next;
    notifyListeners();
  }

  void reset() {
    if (_value == UserPreferences.defaults) return;
    _value = UserPreferences.defaults;
    notifyListeners();
  }
}
