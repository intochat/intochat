import 'dart:async';

import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/runtime/window/desktop_window_service.dart';

/// Coordinates Stage 5 Step-Out / Fly-Back companion choreography, anticipation
/// delays, and single-mascot docking state for [IntoChatApp].
final class CompanionStageController {
  CompanionStageController(this._windows);

  final DesktopWindowService _windows;
  final ValueNotifier<bool> orbDockedLocally = ValueNotifier<bool>(true);

  Timer? _dockFallbackTimer;
  Timer? _stepOutDelayTimer;
  Offset? _lastStageAnchor;
  double? _lastStageHaloSize;
  bool _lastStageReducedMotion = false;
  bool _orbActuallyFloating = false;
  String? _lastStageKey;
  String? _lastStageMascot;
  bool _disposed = false;

  void handleOrbDocked() {
    _dockFallbackTimer?.cancel();
    _dockFallbackTimer = null;
    if (!orbDockedLocally.value) {
      orbDockedLocally.value = true;
    }
  }

  void syncExternalState({required String mascotId, required bool enabled}) {
    _orbActuallyFloating = enabled;
    unawaited(_windows.setMascot(mascotId));
    unawaited(_windows.setCompanionOrbVisible(enabled));
  }

  void resetStage() {
    _stepOutDelayTimer?.cancel();
    _stepOutDelayTimer = null;
    _lastStageAnchor = null;
    _lastStageHaloSize = null;
    _lastStageKey = null;
  }

  void unregisterStageAnchor() {
    _lastStageAnchor = null;
    _lastStageHaloSize = null;
  }

  void syncStageAnchor({
    required String stageKey,
    required String mascotId,
    required bool dockedExternally,
    required Offset haloCenterLogical,
    required double haloSize,
    required bool reducedMotion,
    String? statusLabel,
    void Function(String mascotId, bool orbVisible)? onStateChanged,
  }) {
    _lastStageAnchor = haloCenterLogical;
    _lastStageHaloSize = haloSize;
    _lastStageReducedMotion = reducedMotion;

    final isPageSwitch = _lastStageKey != stageKey;
    _lastStageKey = stageKey;

    if (dockedExternally == _orbActuallyFloating) {
      _stepOutDelayTimer?.cancel();
      _stepOutDelayTimer = null;
      if (_lastStageMascot != mascotId) {
        _lastStageMascot = mascotId;
        if (_orbActuallyFloating) {
          unawaited(_windows.setMascot(mascotId));
        }
      }
      return;
    }

    _lastStageMascot = mascotId;
    _stepOutDelayTimer?.cancel();
    _stepOutDelayTimer = null;
    _dockFallbackTimer?.cancel();
    _dockFallbackTimer = null;

    if (dockedExternally) {
      final delay = reducedMotion
          ? Duration.zero
          : (isPageSwitch ? const Duration(milliseconds: 320) : Duration.zero);

      Future<void> fireStepOut() async {
        if (_disposed) return;
        _orbActuallyFloating = true;
        orbDockedLocally.value = false;
        onStateChanged?.call(mascotId, true);
        final anchor = _lastStageAnchor ?? haloCenterLogical;
        final ok = await _windows.transitionCompanionOrb(
          dockedExternal: true,
          mascot: mascotId,
          anchorLogicalX: anchor.dx,
          anchorLogicalY: anchor.dy,
          anchorSize: _lastStageHaloSize ?? haloSize,
          reducedMotion: _lastStageReducedMotion,
          statusLabel: statusLabel,
        );
        if (!ok && !_disposed) {
          _orbActuallyFloating = false;
          orbDockedLocally.value = true;
          onStateChanged?.call(mascotId, false);
        }
      }

      if (delay == Duration.zero) {
        unawaited(fireStepOut());
      } else {
        orbDockedLocally.value = true;
        _stepOutDelayTimer = Timer(delay, () => unawaited(fireStepOut()));
      }
    } else {
      _orbActuallyFloating = false;
      onStateChanged?.call(mascotId, false);
      final delay = reducedMotion
          ? Duration.zero
          : (isPageSwitch ? const Duration(milliseconds: 220) : Duration.zero);

      if (reducedMotion) {
        orbDockedLocally.value = true;
      } else {
        orbDockedLocally.value = false;
        _dockFallbackTimer = Timer(
          Duration(milliseconds: delay.inMilliseconds + 720),
          handleOrbDocked,
        );
      }

      void fireFlyBack() {
        if (_disposed) return;
        final anchor = _lastStageAnchor ?? haloCenterLogical;
        unawaited(
          _windows.transitionCompanionOrb(
            dockedExternal: false,
            mascot: mascotId,
            anchorLogicalX: anchor.dx,
            anchorLogicalY: anchor.dy,
            anchorSize: _lastStageHaloSize ?? haloSize,
            reducedMotion: _lastStageReducedMotion,
          ),
        );
      }

      if (delay == Duration.zero) {
        fireFlyBack();
      } else {
        _stepOutDelayTimer = Timer(delay, fireFlyBack);
      }
    }
  }

  void dispose() {
    _disposed = true;
    _stepOutDelayTimer?.cancel();
    _dockFallbackTimer?.cancel();
    orbDockedLocally.dispose();
  }
}
