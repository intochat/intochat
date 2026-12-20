part of 'desktop_window_controller.dart';

extension DesktopWindowControllerSync on DesktopWindowController {
  void autoArrange(Size desk) {
    if (_disposed) return;
    _deskSize = desk;
    final unpinnedStates = <DesktopWindowState>[
      for (final id in _zOrder)
        if (_windowStates[id] != null &&
            !_windowStates[id]!.minimized &&
            !_windowStates[id]!.isPinned)
          _windowStates[id]!,
    ];
    if (unpinnedStates.isEmpty) return;

    final cols = unpinnedStates.length == 1 ? 1 : 2;
    final rows = (unpinnedStates.length / cols).ceil();
    const pad = 24.0;
    const gap = 16.0;
    final cellW = ((desk.width - pad * 2 - gap * (cols - 1)) / cols).clamp(
      360.0,
      960.0,
    );
    final cellH = ((desk.height - pad * 2 - gap * (rows - 1)) / rows).clamp(
      260.0,
      680.0,
    );

    for (var i = 0; i < unpinnedStates.length; i++) {
      final col = i % cols;
      final row = i ~/ cols;
      unpinnedStates[i].setBounds(
        Rect.fromLTWH(
          pad + col * (cellW + gap),
          pad + row * (cellH + gap),
          cellW,
          cellH,
        ),
      );
    }
    _normalizeZOrder();
    _notify();
  }

  void _onSessionChanged() {
    if (_disposed) return;
    _syncFromSession(notify: true);
  }

  void _syncFromSession({required bool notify}) {
    final brainId = _session.brainId;
    if (brainId.isNotEmpty && _lastBrainId != brainId) {
      _clearLocalWindowGeometry();
      _showDesktopOnly = false;
      _lastBrainId = brainId;
    }

    final projection = _session.projection;
    if (projection == null) {
      if (_windowStates.isNotEmpty || _zOrder.isNotEmpty) {
        _clearLocalWindowGeometry();
      }
      if (notify) _notify();
      return;
    }

    final windows = projection.windows;
    for (var i = 0; i < windows.length; i++) {
      final spec = windows[i];
      final existing = _windowStates[spec.id];
      if (existing == null) {
        _windowStates[spec.id] = DesktopWindowState(
          id: spec.numericId,
          appId: spec.appId,
          title: spec.title,
          neuronUri: 'neuron://$brainId/apps/${spec.appId}',
          bounds: _initialWindowBounds(i, _deskSize),
          zoomed: _shouldLaunchMaximized(spec.appId),
        );
        if (!_zOrder.contains(spec.id)) {
          _zOrder.add(spec.id);
        }
      } else {
        existing.title = spec.title;
        if (!_zOrder.contains(spec.id)) {
          _zOrder.add(spec.id);
        }
      }
    }

    final activeIds = {for (final w in windows) w.id};
    _windowStates.removeWhere((id, state) {
      final gone = !activeIds.contains(id);
      if (gone) state.dispose();
      return gone;
    });
    _zOrder.removeWhere((id) => !activeIds.contains(id));

    final focusedViewId = projection.focusedViewId;
    if (focusedViewId != null && focusedViewId != _lastFocusedViewId) {
      _lastFocusedViewId = focusedViewId;
      for (final w in windows) {
        if (w.activeTabId == focusedViewId ||
            w.tabs.any((t) => t.id == focusedViewId)) {
          _zOrder.remove(w.id);
          _zOrder.add(w.id);
          break;
        }
      }
    }
    _normalizeZOrder();
    if (notify) _notify();
  }

  void _normalizeZOrder() {
    final seen = <String>{};
    final unpinned = <String>[];
    final pinned = <String>[];
    for (final id in _zOrder) {
      if (!seen.add(id)) continue;
      if (_windowStates[id]?.isPinned ?? false) {
        pinned.add(id);
      } else {
        unpinned.add(id);
      }
    }
    _zOrder
      ..clear()
      ..addAll(unpinned)
      ..addAll(pinned);
  }

  Rect _initialWindowBounds(int index, Size desk) {
    final w = (desk.width * 0.64).clamp(680.0, 980.0);
    final h = (desk.height * 0.78).clamp(460.0, 680.0);
    final baseLeft = desk.width > 1180
        ? (desk.width - w - 36).clamp(380.0, desk.width - w - 24)
        : ((desk.width - w) / 2).clamp(16.0, max(16.0, desk.width - w - 16));
    final baseTop = ((desk.height - h) / 2 - 12).clamp(
      18.0,
      max(18.0, desk.height - h - 18),
    );
    final offset = (index % 5) * 28.0;
    return Rect.fromLTWH(
      (baseLeft - offset).clamp(16.0, max(16.0, desk.width - w - 16)),
      (baseTop + offset).clamp(16.0, max(16.0, desk.height - h - 16)),
      w,
      h,
    );
  }

  bool _shouldLaunchMaximized(String appId) =>
      _session.catalogById[appId.trim().toLowerCase()]?.launch ==
      AppLaunch.maximized;

  void _clearLocalWindowGeometry() {
    for (final state in _windowStates.values) {
      state.dispose();
    }
    _windowStates.clear();
    _zOrder.clear();
    _lastFocusedViewId = null;
  }

}
