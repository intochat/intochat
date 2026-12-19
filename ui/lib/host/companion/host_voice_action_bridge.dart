import 'dart:async';

import 'package:flutter/foundation.dart';

import '../../src/calls/call_session_controller.dart';
import '../windowing/host_window_manager.dart';
import 'host_tray_and_orb_controller.dart';

/// Factory creating a tool-capable voice [CallSessionController] (such as
/// `TalkCallSessionController` over `/ai/talk`) in the main host process.
typedef HostVoiceSessionFactory = Future<CallSessionController> Function({
  String? mascotId,
});

/// Main-host voice action bridge (Option 1A):
///
/// Keeps a single [CallSessionController] inside the main host process, maps
/// `CallAgentPhase` + `CallToolActivity` -> `{state, audioLevel, activeToolLabel}`,
/// spawns native windows (e.g., `figcraft`) via [HostWindowManager] when tools
/// open apps, and pushes lightweight state updates to the floating companion orb
/// via [HostTrayAndOrbController.pushCompanionState].
class HostVoiceActionBridge extends ChangeNotifier {
  HostVoiceActionBridge({
    required this.trayController,
    required this.windowManager,
    this.sessionFactory,
    this.happyDuration = const Duration(milliseconds: 1500),
  });

  final HostTrayAndOrbController trayController;
  final HostWindowManager windowManager;
  final HostVoiceSessionFactory? sessionFactory;
  final Duration happyDuration;

  CallSessionController? _session;
  bool _ownsSession = false;
  bool _disposed = false;
  bool _hadRunningToolInTurn = false;
  final Set<String> _launchedToolCallIds = <String>{};
  Timer? _happyTimer;

  String _stateName = 'idle';
  String? _activeToolLabel;
  double _audioLevel = 0.0;

  String get stateName => _stateName;
  String? get activeToolLabel => _activeToolLabel;
  double get audioLevel => _audioLevel;
  bool get isActive =>
      _session != null && (_session!.isConnected || _session!.isConnecting);

  /// Starts a voice session if idle, or stops it if already active.
  Future<void> toggleVoiceSession({String? mascotId}) async {
    if (isActive) {
      await stopVoiceSession();
    } else {
      await startVoiceSession(mascotId: mascotId);
    }
  }

  /// Starts a host-owned voice turn for [mascotId] (defaults to active mascot).
  Future<void> startVoiceSession({String? mascotId}) async {
    if (_disposed) return;
    if (mascotId != null && mascotId.trim().isNotEmpty) {
      await trayController.setMascot(mascotId);
    }
    if (_session != null) {
      _syncFromSession();
      return;
    }
    final factory = sessionFactory;
    if (factory == null) {
      await _publishState(state: 'listening', audioLevel: 0.0);
      return;
    }
    final created = await factory(mascotId: trayController.mascotId);
    if (_disposed) {
      await created.disconnect();
      return;
    }
    attachSession(created, ownsSession: true);
  }

  /// Stops and detaches the active voice session.
  Future<void> stopVoiceSession() async {
    _happyTimer?.cancel();
    _happyTimer = null;
    final current = _session;
    final shouldDisconnect = _ownsSession;
    detachSession();
    if (current != null && shouldDisconnect) {
      await current.disconnect();
    }
    await _publishState(state: 'idle', audioLevel: 0.0);
  }

  /// Attaches an existing [CallSessionController] (e.g. `TalkCallSessionController`)
  /// so its phase and tool events drive the desktop companion mascot.
  void attachSession(
    CallSessionController session, {
    bool ownsSession = false,
  }) {
    if (identical(_session, session)) return;
    detachSession();
    _session = session;
    _ownsSession = ownsSession;
    _launchedToolCallIds.clear();
    _hadRunningToolInTurn = false;
    session.addListener(_syncFromSession);
    _syncFromSession();
  }

  /// Detaches the currently watched [CallSessionController].
  void detachSession() {
    _session?.removeListener(_syncFromSession);
    _session = null;
    _ownsSession = false;
    _launchedToolCallIds.clear();
    _hadRunningToolInTurn = false;
  }

  /// Resolves a native app ID to spawn when a voice tool opens a studio/app.
  static String? resolveNativeAppId(CallToolActivity tool) {
    final name = tool.name.toLowerCase();
    final label = tool.label.toLowerCase();
    if (name.contains('figcraft') || label.contains('figcraft')) {
      return 'figcraft';
    }
    if (name.contains('effectcraft') || label.contains('effectcraft')) {
      return 'effectcraft';
    }
    if (name.contains('codebase') || label.contains('codebase')) {
      return 'codebase';
    }
    if (name.contains('settings') || label.contains('settings')) {
      return 'settings';
    }
    if (name.startsWith('screen.open_app:')) {
      final app = name.substring('screen.open_app:'.length).trim();
      return app.isEmpty ? null : app;
    }
    return null;
  }

  void _syncFromSession() {
    final session = _session;
    if (_disposed || session == null) return;

    final runningTools = session.activeTools
        .where((t) => t.status == 'running')
        .toList(growable: false);

    if (runningTools.isNotEmpty) {
      _happyTimer?.cancel();
      _hadRunningToolInTurn = true;
      final primary = runningTools.last;
      final label = primary.label.trim().isNotEmpty
          ? primary.label.trim()
          : primary.name;
      for (final tool in runningTools) {
        _maybeLaunchToolApp(tool);
      }
      unawaited(
        _publishState(
          state: 'acting',
          audioLevel: session.remoteAudioLevel,
          activeToolLabel: label,
        ),
      );
      return;
    }

    final phase = session.inoPhase;
    if (phase == CallAgentPhase.failed) {
      _hadRunningToolInTurn = false;
      unawaited(_publishState(state: 'error', audioLevel: 0.0));
      return;
    }

    if (_hadRunningToolInTurn &&
        (phase == CallAgentPhase.listening ||
            phase == CallAgentPhase.waiting)) {
      _hadRunningToolInTurn = false;
      unawaited(_enterHappyState(returnToListening: session.isConnected));
      return;
    }

    final nextState = switch (phase) {
      CallAgentPhase.listening => 'listening',
      CallAgentPhase.thinking || CallAgentPhase.connecting => 'thinking',
      CallAgentPhase.speaking => 'speaking',
      CallAgentPhase.waiting => 'idle',
      CallAgentPhase.failed => 'error',
    };
    final level = nextState == 'speaking'
        ? session.remoteAudioLevel
        : nextState == 'listening'
        ? session.localAudioLevel
        : 0.0;
    unawaited(_publishState(state: nextState, audioLevel: level));
  }

  void _maybeLaunchToolApp(CallToolActivity tool) {
    if (!_launchedToolCallIds.add(tool.callId)) return;
    final appId = resolveNativeAppId(tool);
    if (appId == null) return;
    unawaited(
      windowManager.openOrFocusApp(appId: appId, forceNativeWindow: true),
    );
  }

  Future<void> _enterHappyState({required bool returnToListening}) async {
    _happyTimer?.cancel();
    await _publishState(state: 'happy', audioLevel: 0.0);
    _happyTimer = Timer(happyDuration, () {
      if (_disposed) return;
      final next = returnToListening && (_session?.isConnected ?? false)
          ? 'listening'
          : 'idle';
      unawaited(_publishState(state: next, audioLevel: 0.0));
    });
  }

  Future<void> _publishState({
    required String state,
    required double audioLevel,
    String? activeToolLabel,
  }) async {
    final clamped = audioLevel.clamp(0.0, 1.0);
    if (_stateName == state &&
        _activeToolLabel == activeToolLabel &&
        (_audioLevel - clamped).abs() < 0.005) {
      return;
    }
    _stateName = state;
    _activeToolLabel = activeToolLabel;
    _audioLevel = clamped;
    notifyListeners();
    await trayController.pushCompanionState(
      mascot: trayController.mascotId,
      state: state,
      audioLevel: clamped,
      activeToolLabel: activeToolLabel,
    );
  }

  @override
  void dispose() {
    _disposed = true;
    _happyTimer?.cancel();
    detachSession();
    super.dispose();
  }
}
