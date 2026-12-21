import 'dart:async';

import 'package:flutter/foundation.dart';
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';

import '../../src/widgets/ino/living_mascot.dart';
import '../windowing/host_window_manager.dart';
import 'companion_local_cache.dart';
import 'companion_mascot_widget.dart';

part 'host_tray_and_orb_models.dart';

class HostTrayAndOrbController extends ChangeNotifier {
  HostTrayAndOrbController({
    this.channel = kHostShellChannel,
    this.onStartVoiceRecord,
    this.onOpenChat,
    this.onOpenConsole,
    this.onOpenSettings,
    this.onCompanionOrbToggled,
    this.onSwitchMascot,
    this.onSnapOrbToEdge,
    this.onDeepLink,
    this.onWebBridgeReady,
    this.localCache = const CompanionLocalCache(),
    DateTime Function()? now,
  }) : _now = now ?? DateTime.now {
    channel.setMethodCallHandler(_handleNativeCall);
  }

  static const Duration _paletteDebounceWindow = Duration(milliseconds: 80);

  final MethodChannel channel;
  final CompanionLocalCache localCache;
  final DateTime Function() _now;
  final VoidCallback? onStartVoiceRecord;
  final VoidCallback? onOpenChat;
  final VoidCallback? onOpenConsole;
  final VoidCallback? onOpenSettings;
  final ValueChanged<bool>? onCompanionOrbToggled;
  final ValueChanged<String>? onSwitchMascot;
  final ValueChanged<Offset>? onSnapOrbToEdge;
  final ValueChanged<Uri>? onDeepLink;
  final ValueChanged<String>? onWebBridgeReady;

  InoPersonaState _personaState = InoPersonaState.idle;
  bool _companionOrbEnabled = false;
  bool _disposed = false;
  String _mascotId = 'ino';
  String _globalHotkey = defaultTargetPlatform == TargetPlatform.macOS
      ? '⌘/+/'
      : 'Ctrl+/+/';
  String _companionStateName = 'idle';
  double _audioLevel = 0.0;
  String? _activeToolLabel;
  DateTime? _lastQuickPaletteAt;

  InoPersonaState get personaState => _personaState;
  bool get companionOrbEnabled => _companionOrbEnabled;
  String get mascotId => _mascotId;
  String get globalHotkey => _globalHotkey;
  String get companionStateName => _companionStateName;
  double get audioLevel => _audioLevel;
  String? get activeToolLabel => _activeToolLabel;

  static String normalizeMascotId(String mascotId) {
    final lower = mascotId.trim().toLowerCase();
    return kCompanionMascotIds.contains(lower) ? lower : 'ino';
  }

  void triggerQuickPalette() {
    if (_disposed) return;
    final current = _now();
    final previous = _lastQuickPaletteAt;
    if (previous != null &&
        current.difference(previous) < _paletteDebounceWindow) {
      return;
    }
    _lastQuickPaletteAt = current;
    onOpenConsole?.call();
  }

  Future<void> syncPersonaState(InoPersonaState state) async {
    if (_disposed ||
        (_personaState == state && _companionStateName == state.name)) {
      return;
    }
    _personaState = state;
    _companionStateName = state.name;
    notifyListeners();
    await _invokeSafe('updatePresenceState', {'state': state.name});
  }

  Future<void> hydrateFromCache() async {
    final cached = await localCache.read();
    if (_disposed || cached == null) return;
    final nextMascot = normalizeMascotId(cached.mascotId);
    final changed =
        _companionOrbEnabled != cached.enabled || _mascotId != nextMascot;
    _companionOrbEnabled = cached.enabled;
    _mascotId = nextMascot;
    if (changed) notifyListeners();
    await Future.wait([
      _invokeSafe('setMascot', {'mascot': _mascotId}),
      _invokeSafe('setCompanionOrbVisible', {
        'visible': _companionOrbEnabled,
        'enabled': _companionOrbEnabled,
      }),
    ]);
  }

  Future<void> applyFromKernel({String? mascotId, bool? enabled}) async {
    if (_disposed) return;
    final nextMascot = mascotId != null
        ? normalizeMascotId(mascotId)
        : _mascotId;
    final nextEnabled = enabled ?? _companionOrbEnabled;
    final mascotChanged = _mascotId != nextMascot;
    final enabledChanged = _companionOrbEnabled != nextEnabled;
    if (!mascotChanged && !enabledChanged) return;
    _mascotId = nextMascot;
    _companionOrbEnabled = nextEnabled;
    notifyListeners();
    unawaited(
      localCache.write(
        CompanionLocalConfig(
          enabled: _companionOrbEnabled,
          mascotId: _mascotId,
        ),
      ),
    );
    await Future.wait([
      if (mascotChanged) _invokeSafe('setMascot', {'mascot': _mascotId}),
      if (enabledChanged)
        _invokeSafe('setCompanionOrbVisible', {
          'visible': _companionOrbEnabled,
          'enabled': _companionOrbEnabled,
        }),
    ]);
  }

  Future<void> setCompanionOrbEnabled(bool enabled) async {
    if (_disposed || _companionOrbEnabled == enabled) return;
    _companionOrbEnabled = enabled;
    notifyListeners();
    onCompanionOrbToggled?.call(enabled);
    unawaited(
      localCache.write(
        CompanionLocalConfig(
          enabled: _companionOrbEnabled,
          mascotId: _mascotId,
        ),
      ),
    );
    await _invokeSafe('setCompanionOrbVisible', {
      'visible': enabled,
      'enabled': enabled,
    });
  }

  Future<void> setMascot(String mascotId) async {
    if (_disposed) return;
    final normalized = normalizeMascotId(mascotId);
    if (_mascotId == normalized) return;
    _mascotId = normalized;
    notifyListeners();
    onSwitchMascot?.call(normalized);
    unawaited(
      localCache.write(
        CompanionLocalConfig(
          enabled: _companionOrbEnabled,
          mascotId: _mascotId,
        ),
      ),
    );
    await _invokeSafe('setMascot', {'mascot': normalized});
  }

  Future<void> setGlobalHotkey(String hotkey) async {
    final trimmed = hotkey.trim();
    if (trimmed.isEmpty || _globalHotkey == trimmed) return;
    _globalHotkey = trimmed;
    notifyListeners();
    await _invokeSafe('setGlobalHotkey', {'hotkey': trimmed});
  }

  Future<void> pushCompanionState({
    String? mascot,
    required String state,
    double audioLevel = 0.0,
    String? activeToolLabel,
  }) async {
    final nextMascot = mascot != null ? normalizeMascotId(mascot) : _mascotId;
    final clampedAudio = audioLevel.clamp(0.0, 1.0);
    _mascotId = nextMascot;
    _companionStateName = state;
    _personaState = CompanionMascotWidget.mapPersonaState(state);
    _audioLevel = clampedAudio;
    _activeToolLabel = activeToolLabel;
    notifyListeners();
    await _invokeSafe('pushCompanionState', {
      'mascot': nextMascot,
      'state': state,
      'audioLevel': clampedAudio,
      'activeToolLabel': ?activeToolLabel,
    });
  }

  Future<void> _invokeSafe(String method, Map<String, Object?> args) async {
    try {
      await channel.invokeMethod<void>(method, args);
    } on MissingPluginException {
      return;
    } on PlatformException {
      return;
    }
  }

  Future<dynamic> _handleNativeCall(MethodCall call) async {
    final args = call.arguments;
    final method = call.method == 'onHostCommand' && args is Map
        ? (args['command'] as String? ?? '')
        : call.method;
    switch (method) {
      case 'startVoiceRecord':
        onStartVoiceRecord?.call();
      case 'openChat':
        onOpenChat?.call();
      case 'openConsole':
        triggerQuickPalette();
      case 'openSettings':
        onOpenSettings?.call();
      case 'switchMascot':
        await _handleSwitchMascotCall(args);
      case 'snapOrbToEdge':
        _handleSnapOrbCall(args);
      case 'openDeepLink':
        _handleOpenDeepLinkCall(args);
      case 'toggleCompanionOrb':
        _handleToggleOrbCall(args);
      case 'webBridgeReady':
        final windowId = args is Map ? args['windowId'] as String? : null;
        if (windowId != null && windowId.isNotEmpty) {
          onWebBridgeReady?.call(windowId);
        }
    }
  }

  Future<void> _handleSwitchMascotCall(dynamic args) async {
    final raw = args is Map
        ? (args['mascot'] ?? args['mascotId']) as String?
        : null;
    if (raw != null && raw.isNotEmpty) {
      await setMascot(raw);
      return;
    }
    final idx = kCompanionMascotIds.indexOf(_mascotId);
    final next = kCompanionMascotIds[(idx + 1) % kCompanionMascotIds.length];
    await setMascot(next);
  }

  void _handleSnapOrbCall(dynamic args) {
    if (args is! Map) return;
    final dx = (args['dx'] ?? args['x'] ?? 0) as num;
    final dy = (args['dy'] ?? args['y'] ?? 0) as num;
    onSnapOrbToEdge?.call(Offset(dx.toDouble(), dy.toDouble()));
  }

  void _handleOpenDeepLinkCall(dynamic args) {
    final rawUri = args is Map ? args['uri'] as String? : null;
    final parsed = rawUri != null ? Uri.tryParse(rawUri) : null;
    if (parsed != null) onDeepLink?.call(parsed);
  }

  void _handleToggleOrbCall(dynamic args) {
    final next = args is Map && args['enabled'] is bool
        ? args['enabled'] as bool
        : !_companionOrbEnabled;
    _companionOrbEnabled = next;
    notifyListeners();
    onCompanionOrbToggled?.call(next);
  }

  @override
  void dispose() {
    _disposed = true;
    channel.setMethodCallHandler(null);
    super.dispose();
  }
}
