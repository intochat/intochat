import 'package:flutter/material.dart';
import 'package:flutter/services.dart';

import '../../src/widgets/ino/ino_orb_v2.dart';
import '../windowing/host_window_manager.dart';
import 'companion_mascot_widget.dart';

/// Dart bridge over `MethodChannel('intochat.os/host_shell')` that syncs
/// mascot state, global hotkey, and companion orb ergonomics to the native
/// Menu Bar / System Tray and companion window.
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
  }) {
    channel.setMethodCallHandler(_handleNativeCall);
  }

  final MethodChannel channel;
  final VoidCallback? onStartVoiceRecord;
  final VoidCallback? onOpenChat;
  final VoidCallback? onOpenConsole;
  final VoidCallback? onOpenSettings;
  final ValueChanged<bool>? onCompanionOrbToggled;
  final ValueChanged<String>? onSwitchMascot;
  final ValueChanged<Offset>? onSnapOrbToEdge;
  final ValueChanged<Uri>? onDeepLink;

  InoPersonaState _personaState = InoPersonaState.idle;
  bool _companionOrbEnabled = false;
  String _mascotId = 'ino';
  String _globalHotkey = 'Alt+Space';
  String _companionStateName = 'idle';
  double _audioLevel = 0.0;
  String? _activeToolLabel;

  InoPersonaState get personaState => _personaState;

  /// Opt-in floating desktop companion mascot — **off by default**.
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

  /// Pushes the active [InoPersonaState] to the native Menu Bar / System Tray.
  Future<void> syncPersonaState(InoPersonaState state) async {
    if (_personaState == state && _companionStateName == state.name) return;
    _personaState = state;
    _companionStateName = state.name;
    notifyListeners();
    await _invokeSafe('updatePresenceState', {'state': state.name});
  }

  /// Toggles the opt-in floating desktop companion window.
  Future<void> setCompanionOrbEnabled(bool enabled) async {
    if (_companionOrbEnabled == enabled) return;
    _companionOrbEnabled = enabled;
    notifyListeners();
    onCompanionOrbToggled?.call(enabled);
    await _invokeSafe('setCompanionOrbVisible', {
      'visible': enabled,
      'enabled': enabled,
    });
  }

  /// Switches the active mascot (`ino` / `sizzy` / `yasya`) and syncs native.
  Future<void> setMascot(String mascotId) async {
    final normalized = normalizeMascotId(mascotId);
    if (_mascotId == normalized) return;
    _mascotId = normalized;
    notifyListeners();
    onSwitchMascot?.call(normalized);
    await _invokeSafe('setMascot', {'mascot': normalized});
  }

  /// Registers or updates the system-wide global Console hotkey.
  Future<void> setGlobalHotkey(String hotkey) async {
    final trimmed = hotkey.trim();
    if (trimmed.isEmpty || _globalHotkey == trimmed) return;
    _globalHotkey = trimmed;
    notifyListeners();
    await _invokeSafe('setGlobalHotkey', {'hotkey': trimmed});
  }

  /// Pushes full companion state (including `happy` / `sleeping` and
  /// `activeToolLabel`) to the companion orb process over `intochat.os/host_shell`.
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
      // Ignore when native runner is not attached (e.g. widget tests).
    } on PlatformException {
      // Ignore platform errors to keep UI responsive.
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
        onOpenConsole?.call();
      case 'openSettings':
        onOpenSettings?.call();
      case 'switchMascot':
        final raw = args is Map
            ? (args['mascot'] ?? args['mascotId']) as String?
            : null;
        if (raw != null && raw.isNotEmpty) {
          final normalized = normalizeMascotId(raw);
          _mascotId = normalized;
          notifyListeners();
          onSwitchMascot?.call(normalized);
        }
      case 'snapOrbToEdge':
        if (args is Map) {
          final dx = (args['dx'] ?? args['x'] ?? 0) as num;
          final dy = (args['dy'] ?? args['y'] ?? 0) as num;
          onSnapOrbToEdge?.call(Offset(dx.toDouble(), dy.toDouble()));
        }
      case 'openDeepLink':
        final rawUri = args is Map ? args['uri'] as String? : null;
        final parsed = rawUri != null ? Uri.tryParse(rawUri) : null;
        if (parsed != null) onDeepLink?.call(parsed);
      case 'toggleCompanionOrb':
        final next = args is Map && args['enabled'] is bool
            ? args['enabled'] as bool
            : !_companionOrbEnabled;
        _companionOrbEnabled = next;
        notifyListeners();
        onCompanionOrbToggled?.call(next);
    }
  }

  @override
  void dispose() {
    channel.setMethodCallHandler(null);
    super.dispose();
  }
}

/// Chromeless, transparent, `148×164` companion root widget for
/// `--into-window-kind=orb`.
class InoCompanionOrbApp extends StatelessWidget {
  const InoCompanionOrbApp({
    super.key,
    this.state = InoPersonaState.idle,
    this.mascotId = 'ino',
    this.stateName,
    this.audioLevel = 0.0,
    this.activeToolLabel,
    this.onTap,
    this.onSecondaryTap,
  });

  final InoPersonaState state;
  final String mascotId;
  final String? stateName;
  final double audioLevel;
  final String? activeToolLabel;
  final VoidCallback? onTap;
  final VoidCallback? onSecondaryTap;

  @override
  Widget build(BuildContext context) {
    return MaterialApp(
      debugShowCheckedModeBanner: false,
      theme: ThemeData(
        canvasColor: Colors.transparent,
        scaffoldBackgroundColor: Colors.transparent,
      ),
      home: Scaffold(
        backgroundColor: Colors.transparent,
        body: Center(
          child: CompanionMascotWidget(
            mascotId: mascotId,
            stateName: stateName ?? state.name,
            audioLevel: audioLevel,
            activeToolLabel: activeToolLabel,
            onOpenChat: onTap ?? _defaultOpenChat,
            onStartVoice: onSecondaryTap ?? _defaultStartVoice,
            onSwitchMascot: (id) => kHostShellChannel.invokeMethod<void>(
              'switchMascot',
              {'mascot': id},
            ).ignore(),
            onHideToTray: () => kHostShellChannel.invokeMethod<void>(
              'setCompanionOrbVisible',
              {'visible': false, 'enabled': false},
            ).ignore(),
            onOpenSettings: () =>
                kHostShellChannel.invokeMethod<void>('openSettings').ignore(),
            onSnapToEdge: (offset) => kHostShellChannel.invokeMethod<void>(
              'snapOrbToEdge',
              {'dx': offset.dx, 'dy': offset.dy},
            ).ignore(),
          ),
        ),
      ),
    );
  }

  static void _defaultOpenChat() {
    kHostShellChannel.invokeMethod<void>('openChat').ignore();
  }

  static void _defaultStartVoice() {
    kHostShellChannel.invokeMethod<void>('startVoiceRecord').ignore();
  }
}
