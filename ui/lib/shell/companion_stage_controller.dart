import 'dart:async';

import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/runtime/window/desktop_window_service.dart';

/// Tracks onboarding companion orb stage anchor and external dock transitions.
final class CompanionStageController {
  CompanionStageController(this._windows);

  final DesktopWindowService _windows;
  final ValueNotifier<bool> orbDockedLocally = ValueNotifier<bool>(true);
  Timer? _dockFallbackTimer;
  Offset? lastAnchor;
  double? lastHaloSize;
  bool lastReducedMotion = false;
  bool? _lastDockedExternal;
  String? _lastMascot;

  void handleCompanionOrbDocked() {
    _dockFallbackTimer?.cancel();
    _dockFallbackTimer = null;
    if (!orbDockedLocally.value) {
      orbDockedLocally.value = true;
    }
  }

  /// Syncs stage anchor state and returns the updated `(activeMascot, orbVisible)`
  /// when changes occurred, or `null` when unchanged.
  ({String mascotId, bool? orbVisible})? syncStageAnchor({
    required String mascotId,
    required bool dockedExternally,
    required Offset haloCenterLogical,
    required double haloSize,
    required bool reducedMotion,
    String? statusLabel,
  }) {
    lastAnchor = haloCenterLogical;
    lastHaloSize = haloSize;
    lastReducedMotion = reducedMotion;

    final mascotChanged = _lastMascot != mascotId;
    final dockChanged = _lastDockedExternal != dockedExternally;
    if (!mascotChanged && !dockChanged) {
      return null;
    }
    _lastMascot = mascotId;
    _lastDockedExternal = dockedExternally;

    if (!dockChanged && mascotChanged) {
      unawaited(_windows.setMascot(mascotId));
      return (mascotId: mascotId, orbVisible: null);
    }

    if (dockedExternally) {
      _dockFallbackTimer?.cancel();
      orbDockedLocally.value = false;
      unawaited(
        _windows.transitionCompanionOrb(
          dockedExternal: true,
          mascot: mascotId,
          anchorLogicalX: haloCenterLogical.dx,
          anchorLogicalY: haloCenterLogical.dy,
          anchorSize: haloSize,
          reducedMotion: reducedMotion,
          statusLabel: statusLabel,
        ),
      );
    } else {
      _dockFallbackTimer?.cancel();
      if (reducedMotion) {
        orbDockedLocally.value = true;
      } else {
        _dockFallbackTimer = Timer(
          const Duration(milliseconds: 380),
          handleCompanionOrbDocked,
        );
      }
      unawaited(
        _windows.transitionCompanionOrb(
          dockedExternal: false,
          mascot: mascotId,
          anchorLogicalX: haloCenterLogical.dx,
          anchorLogicalY: haloCenterLogical.dy,
          anchorSize: haloSize,
          reducedMotion: reducedMotion,
        ),
      );
    }
    return (mascotId: mascotId, orbVisible: dockedExternally);
  }

  void unregisterStageAnchor() {
    lastAnchor = null;
    lastHaloSize = null;
    _lastDockedExternal = null;
  }

  void dispose() {
    _dockFallbackTimer?.cancel();
    orbDockedLocally.dispose();
  }
}
