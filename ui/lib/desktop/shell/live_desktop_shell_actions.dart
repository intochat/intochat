part of 'live_desktop_shell.dart';

extension _LiveDesktopShellActionsExtension on _LiveDesktopShellState {
  void _handleChatNavigate({
    required String mode,
    String? threadId,
    String? section,
  }) {
    final nextMode = switch (mode) {
      'people' => ChatWorkspaceMode.people,
      'history' => ChatWorkspaceMode.history,
      _ => ChatWorkspaceMode.thread,
    };
    final nextFriendsTab = switch (section?.trim().toLowerCase()) {
      'requests' => FriendsTab.requests,
      'code' || 'codes' => FriendsTab.codes,
      'add' || 'connected' => FriendsTab.connected,
      _ => null,
    };
    if (!mounted) return;
    _applyState(() {
      _chatInitialMode = nextMode;
      _chatInitialThreadId = threadId;
      _chatInitialFriendsTab = nextFriendsTab;
      _chatNavigationNonce++;
    });
  }

  DesktopGuestChromeConfig _guestChromeFor(String brainId) =>
      DesktopGuestChromeConfig(
        showPill: resolveIsGuestSession(
          isGuest: widget.isGuest,
          isEphemeral: widget.isEphemeral,
          brainId: brainId,
        ),
        remaining: widget.guestRemaining,
        onSaveBrain: widget.onSaveBrain,
      );

  void _clearTransientOverlays() {
    _applyState(() {
      _popover = DesktopPopoverKind.none;
      _allAppsOpen = false;
    });
  }

  void _scheduleDeskSizeSync(Size desk) {
    if (_windows.deskSize == desk || _pendingDeskSize == desk) return;
    _pendingDeskSize = desk;
    WidgetsBinding.instance.addPostFrameCallback((_) {
      final next = _pendingDeskSize;
      _pendingDeskSize = null;
      if (!mounted || next == null) return;
      _windows.updateDeskSize(next);
    });
  }

  void _launchOrFocusApp(
    String appId, {
    String? settingsSection,
    String? openInput,
  }) {
    final normalized = appId.trim().toLowerCase();
    if (normalized.isEmpty) return;
    final isChat = const {
      'ino',
      'chat',
      'friends',
      'app.ino',
      'app.chat',
      'app.friends',
    }.contains(normalized);
    _applyState(() {
      _compactPlace = isChat ? CompactPlace.chat : CompactPlace.active;
    });
    unawaited(
      _router.launchOrFocusApp(
        appId,
        settingsSection: settingsSection,
        openInput: openInput,
      ),
    );
  }

  void _openAppGraph(String appId) => _launchOrFocusApp(
    'creator',
    openInput: 'node:${_session.brainId}/apps/$appId',
  );

  void _openAppSettings(String appId) =>
      _launchOrFocusApp('settings', settingsSection: 'apps/$appId');

  void _inspectSandbox(String appId) {
    unawaited(
      _router.launchOrFocusApp(
        'creator',
        operation: 'inspect',
        extra: {'resource': 'app.$appId'},
      ),
    );
  }

  bool _onHardwareKey(KeyEvent e) {
    if (!mounted) return false;
    if (_hardware.isLocked) return false;
    _hardware.recordUserActivity();
    final kb = HardwareKeyboard.instance;

    if (e is KeyDownEvent &&
        kb.isMetaPressed &&
        (e.physicalKey == PhysicalKeyboardKey.keyL ||
            e.logicalKey == LogicalKeyboardKey.keyL)) {
      if (_hardware.isAvailable) {
        unawaited(_hardware.lockSession());
        return true;
      }
    }

    if (e is KeyUpEvent &&
        (e.physicalKey == PhysicalKeyboardKey.altLeft ||
            e.physicalKey == PhysicalKeyboardKey.altRight ||
            e.logicalKey == LogicalKeyboardKey.altLeft ||
            e.logicalKey == LogicalKeyboardKey.altRight)) {
      if (_switcherOpen) {
        final mru = _windows.mruWindows;
        _applyState(() => _switcherOpen = false);
        if (mru.isNotEmpty) {
          _windows.focusWindow(mru[_switcherIndex.clamp(0, mru.length - 1)]);
        }
        return true;
      }
      return false;
    }

    if (e is KeyUpEvent) return false;

    if (kb.isAltPressed &&
        (e.physicalKey == PhysicalKeyboardKey.backquote ||
            e.logicalKey == LogicalKeyboardKey.backquote)) {
      final mru = _windows.mruWindows;
      if (mru.isEmpty) return false;
      _applyState(() {
        _popover = DesktopPopoverKind.none;
        if (!_switcherOpen) {
          _switcherOpen = true;
          _switcherIndex = mru.length > 1 ? 1 : 0;
        } else {
          final delta = kb.isShiftPressed ? -1 : 1;
          _switcherIndex = (_switcherIndex + delta) % mru.length;
          if (_switcherIndex < 0) _switcherIndex += mru.length;
        }
      });
      return true;
    }

    if (e.logicalKey == LogicalKeyboardKey.escape && e is KeyDownEvent) {
      if (_dismissTopOverlay()) return true;
    }

    if (e is KeyDownEvent &&
        e.logicalKey == LogicalKeyboardKey.slash &&
        !kb.isMetaPressed &&
        !kb.isControlPressed &&
        !kb.isAltPressed &&
        !widget.paletteOpen &&
        !_allAppsOpen &&
        _popover == DesktopPopoverKind.none) {
      final primaryFocus = FocusManager.instance.primaryFocus;
      final isTyping = primaryFocus?.context?.widget is EditableText;
      if (!isTyping) {
        widget.onTogglePalette();
        return true;
      }
    }

    return false;
  }

  bool _dismissTopOverlay() {
    if (_allAppsOpen) {
      _applyState(() => _allAppsOpen = false);
      return true;
    }
    if (_switcherOpen) {
      _applyState(() => _switcherOpen = false);
      return true;
    }
    if (_popover != DesktopPopoverKind.none) {
      _applyState(() => _popover = DesktopPopoverKind.none);
      return true;
    }
    return false;
  }

  void _togglePopover(
    DesktopPopoverKind kind, {
    double anchorX = 0,
    String? appId,
  }) {
    _applyState(() {
      if (_popover == kind &&
          (_dockMenuAppId == appId || kind != DesktopPopoverKind.dockMenu)) {
        _popover = DesktopPopoverKind.none;
        _dockMenuAppId = null;
      } else {
        _popover = kind;
        _popoverAnchorX = anchorX;
        _dockMenuAppId = appId;
      }
    });
    if (_popover == DesktopPopoverKind.notifications) {
      unawaited(_session.loadNotifications());
    } else if (_popover == DesktopPopoverKind.tokens) {
      unawaited(_session.loadCompute());
    }
  }
}
