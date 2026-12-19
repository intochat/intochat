import 'dart:convert';

import 'package:flutter/foundation.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart'
    show LocalPreferences, PreferenceStore, UiDensity, UiTheme;

String _text(dynamic value, String fallback) =>
    value is String ? value : fallback;

/// Preference key for persisting whether host mode restores previous windows
/// on startup (`false` by default — Chat-only launch).
const String kRestoreWindowsPrefKey = 'intochatos.host.restore_windows';

class WorkspacePreferences {
  String role = '';
  String theme = 'intochat';
  bool reducedMotion = false;
  bool restorePreviousWindowsOnStartup = false;
  String _density = 'comfortable';

  String get density => _density;
  set density(String value) {
    _density = UiDensity.fromId(value).id;
  }

  bool get compactDensity => _density == 'compact';
  set compactDensity(bool value) {
    if (value) {
      _density = 'compact';
    } else if (_density == 'compact') {
      _density = 'comfortable';
    }
  }

  Map<String, dynamic> toJson() => {
    'role': role,
    'theme': theme,
    'reducedMotion': reducedMotion,
    'restorePreviousWindowsOnStartup': restorePreviousWindowsOnStartup,
    'compactDensity': compactDensity,
    'density': _density,
  };
  WorkspacePreferences();
  factory WorkspacePreferences.fromJson(Map<String, dynamic> json) {
    final prefs = WorkspacePreferences()
      ..role = _text(json['role'], '')
      ..theme = UiTheme.paletteName(_text(json['theme'], 'intochat'))
      ..reducedMotion = json['reducedMotion'] == true
      ..restorePreviousWindowsOnStartup =
          json['restorePreviousWindowsOnStartup'] == true;
    final rawDensity = json['density'];
    if (rawDensity is String && rawDensity.trim().isNotEmpty) {
      prefs.density = rawDensity;
    } else if (json['compactDensity'] == true) {
      prefs.density = 'compact';
    }
    return prefs;
  }
}

/// Device preferences only. Workspace navigation and application data live in neurons.
class WorkspaceStore extends ChangeNotifier {
  WorkspaceStore({this.readPreferences, this.writePreferences});
  final Future<String?> Function()? readPreferences;
  final Future<void> Function(String)? writePreferences;
  WorkspacePreferences settings = WorkspacePreferences();
  bool loaded = false;
  String? persistenceError;
  bool _disposed = false;
  Future<void> _writes = Future.value();
  Future<void> load() async {
    if (loaded) return;
    try {
      final raw = await readPreferences?.call();
      if (raw != null) {
        settings = WorkspacePreferences.fromJson(
          Map<String, dynamic>.from(jsonDecode(raw) as Map),
        );
      }
      persistenceError = null;
    } catch (_) {
      persistenceError = 'Preferences could not be loaded.';
    }
    loaded = true;
    if (!_disposed) notifyListeners();
  }

  Future<void> save() {
    final value = jsonEncode(settings.toJson());
    _writes = _writes.then((_) async {
      try {
        await writePreferences?.call(value);
        persistenceError = null;
      } catch (_) {
        persistenceError = 'Preferences could not be saved.';
      }
      if (!_disposed) notifyListeners();
    });
    if (!_disposed) notifyListeners();
    return _writes;
  }

  Future<void> flush() => _writes;
  @override
  void dispose() {
    _disposed = true;
    super.dispose();
  }
}

/// The device-local `preference` stores, read from and saved to [store].
final class WorkspaceLocalPreferences implements LocalPreferences {
  WorkspaceLocalPreferences(this.store);
  final WorkspaceStore store;

  @override
  String? read(PreferenceStore store) {
    final settings = this.store.settings;
    return switch (store) {
      PreferenceStore.localTheme => settings.theme,
      PreferenceStore.localDensity => settings.density,
      PreferenceStore.localCompactSpacing =>
        settings.compactDensity ? 'on' : 'off',
      PreferenceStore.localReducedMotion =>
        settings.reducedMotion ? 'on' : 'off',
    };
  }

  @override
  Future<void> write(PreferenceStore store, String value) async {
    final settings = this.store.settings;
    switch (store) {
      case PreferenceStore.localTheme:
        settings.theme = UiTheme.paletteName(value);
      case PreferenceStore.localDensity:
        settings.density = value;
      case PreferenceStore.localCompactSpacing:
        settings.compactDensity = value == 'on';
      case PreferenceStore.localReducedMotion:
        settings.reducedMotion = value == 'on';
    }
    await this.store.save();
    if (this.store.persistenceError case final String error) {
      throw StateError(error);
    }
  }
}
