import 'package:flutter/foundation.dart';
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';

import '../../src/widgets/ino/living_mascot.dart';
import '../windowing/host_window_manager.dart';
import 'companion_local_cache.dart';
import 'companion_mascot_widget.dart';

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
    this.localCache = const CompanionLocalCache(),
  }) {
    channel.setMethodCallHandler(_handleNativeCall);
  }

  final MethodChannel channel;
  final CompanionLocalCache localCache;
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
  String _globalHotkey = defaultTargetPlatform == TargetPlatform.macOS
      ? '⌘/+/'
      : 'Ctrl+/+/';
  String _companionStateName = 'idle';
  double _audioLevel = 0.0;
  String? _activeToolLabel;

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

  Future<void> syncPersonaState(InoPersonaState state) async {
    if (_personaState == state && _companionStateName == state.name) return;
    _personaState = state;
    _companionStateName = state.name;
    notifyListeners();
    await _invokeSafe('updatePresenceState', {'state': state.name});
  }

  /// Hydrates companion enabled/mascot state from local cache on startup so
  /// preferences survive rebuilds and restarts without waiting for Kernel.
  Future<void> hydrateFromCache() async {
    final cached = await localCache.read();
    if (cached == null) return;
    final nextMascot = normalizeMascotId(cached.mascotId);
    final changed =
        _companionOrbEnabled != cached.enabled || _mascotId != nextMascot;
    _companionOrbEnabled = cached.enabled;
    _mascotId = nextMascot;
    if (changed) notifyListeners();
    await _invokeSafe('setMascot', {'mascot': _mascotId});
    await _invokeSafe('setCompanionOrbVisible', {
      'visible': _companionOrbEnabled,
      'enabled': _companionOrbEnabled,
    });
  }

  /// Applies companion state projected from the Kernel without invoking
  /// [onSwitchMascot] or [onCompanionOrbToggled], preventing echo loops.
  Future<void> applyFromKernel({String? mascotId, bool? enabled}) async {
    final nextMascot =
        mascotId != null ? normalizeMascotId(mascotId) : _mascotId;
    final nextEnabled = enabled ?? _companionOrbEnabled;
    final mascotChanged = _mascotId != nextMascot;
    final enabledChanged = _companionOrbEnabled != nextEnabled;
    if (!mascotChanged && !enabledChanged) return;
    _mascotId = nextMascot;
    _companionOrbEnabled = nextEnabled;
    notifyListeners();
    await localCache.write(
      CompanionLocalConfig(enabled: _companionOrbEnabled, mascotId: _mascotId),
    );
    if (mascotChanged) {
      await _invokeSafe('setMascot', {'mascot': _mascotId});
    }
    if (enabledChanged) {
      await _invokeSafe('setCompanionOrbVisible', {
        'visible': _companionOrbEnabled,
        'enabled': _companionOrbEnabled,
      });
    }
  }

  Future<void> setCompanionOrbEnabled(bool enabled) async {
    if (_companionOrbEnabled == enabled) return;
    _companionOrbEnabled = enabled;
    notifyListeners();
    onCompanionOrbToggled?.call(enabled);
    await localCache.write(
      CompanionLocalConfig(enabled: _companionOrbEnabled, mascotId: _mascotId),
    );
    await _invokeSafe('setCompanionOrbVisible', {
      'visible': enabled,
      'enabled': enabled,
    });
  }

  Future<void> setMascot(String mascotId) async {
    final normalized = normalizeMascotId(mascotId);
    if (_mascotId == normalized) return;
    _mascotId = normalized;
    notifyListeners();
    onSwitchMascot?.call(normalized);
    await localCache.write(
      CompanionLocalConfig(enabled: _companionOrbEnabled, mascotId: _mascotId),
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
        onOpenConsole?.call();
      case 'openSettings':
        onOpenSettings?.call();
      case 'switchMascot':
        final raw = args is Map
            ? (args['mascot'] ?? args['mascotId']) as String?
            : null;
        if (raw != null && raw.isNotEmpty) {
          await setMascot(raw);
        } else {
          final idx = kCompanionMascotIds.indexOf(_mascotId);
          final next = kCompanionMascotIds[(idx + 1) % kCompanionMascotIds.length];
          await setMascot(next);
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

class InoCompanionOrbApp extends StatefulWidget {
  const InoCompanionOrbApp({
    super.key,
    this.state = InoPersonaState.idle,
    this.mascotId = 'ino',
    this.stateName,
    this.audioLevel = 0.0,
    this.activeToolLabel,
    this.channel = kHostShellChannel,
    this.onTap,
    this.onSecondaryTap,
  });

  final InoPersonaState state;
  final String mascotId;
  final String? stateName;
  final double audioLevel;
  final String? activeToolLabel;
  final MethodChannel channel;
  final VoidCallback? onTap;
  final VoidCallback? onSecondaryTap;

  @override
  State<InoCompanionOrbApp> createState() => _InoCompanionOrbAppState();
}

class _InoCompanionOrbAppState extends State<InoCompanionOrbApp> {
  late String _mascotId;
  late String _stateName;
  late double _audioLevel;
  String? _activeToolLabel;

  @override
  void initState() {
    super.initState();
    _mascotId = HostTrayAndOrbController.normalizeMascotId(widget.mascotId);
    _stateName = widget.stateName ?? widget.state.name;
    _audioLevel = widget.audioLevel;
    _activeToolLabel = widget.activeToolLabel;
    widget.channel.setMethodCallHandler(_handleOrbNativeCall);
  }

  @override
  void didUpdateWidget(covariant InoCompanionOrbApp oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (oldWidget.channel != widget.channel) {
      oldWidget.channel.setMethodCallHandler(null);
      widget.channel.setMethodCallHandler(_handleOrbNativeCall);
    }
    if (oldWidget.mascotId != widget.mascotId) {
      _mascotId = HostTrayAndOrbController.normalizeMascotId(widget.mascotId);
    }
    if (oldWidget.stateName != widget.stateName ||
        oldWidget.state != widget.state) {
      _stateName = widget.stateName ?? widget.state.name;
    }
    if (oldWidget.audioLevel != widget.audioLevel) {
      _audioLevel = widget.audioLevel;
    }
    if (oldWidget.activeToolLabel != widget.activeToolLabel) {
      _activeToolLabel = widget.activeToolLabel;
    }
  }

  @override
  void dispose() {
    widget.channel.setMethodCallHandler(null);
    super.dispose();
  }

  Future<dynamic> _handleOrbNativeCall(MethodCall call) async {
    final args = call.arguments;
    final method = call.method == 'onHostCommand' && args is Map
        ? (args['command'] as String? ?? '')
        : call.method;
    if (!mounted) return;
    switch (method) {
      case 'switchMascot':
      case 'setMascot':
        final raw = args is Map
            ? (args['mascot'] ?? args['mascotId']) as String?
            : null;
        if (raw != null && raw.isNotEmpty) {
          setState(
            () => _mascotId = HostTrayAndOrbController.normalizeMascotId(raw),
          );
        }
      case 'onCompanionState':
      case 'pushCompanionState':
        if (args is Map) {
          setState(() {
            final rawMascot =
                (args['mascot'] ?? args['persona'] ?? args['mascotId'])
                    as String?;
            if (rawMascot != null && rawMascot.isNotEmpty) {
              _mascotId = HostTrayAndOrbController.normalizeMascotId(rawMascot);
            }
            final rawState = args['state'] as String?;
            if (rawState != null && rawState.isNotEmpty) {
              _stateName = rawState;
            }
            final rawAudio = args['audioLevel'];
            if (rawAudio is num) {
              _audioLevel = rawAudio.toDouble().clamp(0.0, 1.0);
            }
            _activeToolLabel = args['activeToolLabel'] as String?;
          });
        }
    }
  }

  void _invokeSafe(String method, [Map<String, Object?>? args]) {
    widget.channel.invokeMethod<void>(method, args).catchError((_) {});
  }

  void _handleSwitchMascot(String id) {
    final normalized = HostTrayAndOrbController.normalizeMascotId(id);
    setState(() => _mascotId = normalized);
    _invokeSafe('setMascot', {'mascot': normalized});
    _invokeSafe('switchMascot', {'mascot': normalized});
  }

  void _handleOpenChat() {
    if (widget.onTap != null) {
      widget.onTap!();
      return;
    }
    _invokeSafe('openChat');
  }

  void _handleStartVoice() {
    setState(() {
      _stateName = _stateName == 'listening' ? 'idle' : 'listening';
    });
    if (widget.onSecondaryTap != null) {
      widget.onSecondaryTap!();
      return;
    }
    _invokeSafe('startVoiceRecord');
  }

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
            mascotId: _mascotId,
            stateName: _stateName,
            audioLevel: _audioLevel,
            activeToolLabel: _activeToolLabel,
            onOpenChat: _handleOpenChat,
            onSubmitPrompt: (prompt) =>
                _invokeSafe('focusMainWindow', {'prompt': prompt}),
            onResizeWindow: (size) => _invokeSafe('setOrbWindowSize', {
              'width': size.width.round(),
              'height': size.height.round(),
            }),
            onStartDrag: () => _invokeSafe('startOrbDrag'),
            onStartVoice: _handleStartVoice,
            onSwitchMascot: _handleSwitchMascot,
            onSleep: () => setState(() => _stateName = 'sleeping'),
            onHideToTray: () => _invokeSafe('setCompanionOrbVisible', {
              'visible': false,
              'enabled': false,
            }),
            onOpenSettings: () => _invokeSafe('openSettings'),
            onSnapToEdge: (offset) => _invokeSafe('snapOrbToEdge', {
              'dx': offset.dx,
              'dy': offset.dy,
            }),
          ),
        ),
      ),
    );
  }
}
