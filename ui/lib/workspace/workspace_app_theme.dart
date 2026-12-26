part of 'workspace_app.dart';

extension _WorkspaceAppTheme on WorkspaceAppState {
  UiThemeSeeds _resolveActiveSeeds(BuildContext context) {
    final effectiveTheme = _effectiveTheme;
    final themeMode = _themeMode ?? UiTheme.modeFor(effectiveTheme);
    final platformBrightness =
        MediaQuery.maybePlatformBrightnessOf(context) ??
        WidgetsBinding.instance.platformDispatcher.platformBrightness;
    final effectiveBrightness = switch (themeMode) {
      ThemeMode.dark => Brightness.dark,
      ThemeMode.light => Brightness.light,
      ThemeMode.system => platformBrightness,
    };
    final localDensity = UiDensity.fromId(store.settings.density);
    final baseSeeds = _baseSeedsFor(
      effectiveTheme,
      effectiveBrightness,
      localDensity,
    );
    final seeds = _withRemoteAppearance(baseSeeds);
    return store.settings.reducedMotion
        ? seeds.copyWith(motion: UiMotionMode.reduced)
        : seeds;
  }

  UiThemeSeeds _baseSeedsFor(
    String effectiveTheme,
    Brightness brightness,
    UiDensity density,
  ) {
    if (_hasCustomThemeSeeds) return _themeSeeds;
    if (_presetOverride != null) {
      return UiThemeSeeds.forPreset(
        _presetOverride!,
        brightness: brightness,
        density: density,
      );
    }
    return UiThemeSeeds.fromStoredTheme(
      effectiveTheme,
      brightness: brightness,
      density: density,
    );
  }

  UiThemeSeeds _withRemoteAppearance(UiThemeSeeds seeds) {
    final prefs = _session?.preferences.value;
    if (prefs == null) return seeds;
    var next = seeds;
    final accent = uiAccentColor(prefs.accent);
    if (accent != null) next = next.copyWith(accent: accent);
    final radius = prefs.radius;
    if (radius != null && radius.isNotEmpty) {
      next = next.copyWith(
        radiusScale: uiEnumOr(UiRadiusScale.values, radius, next.radiusScale),
      );
    }
    final motion = prefs.motion;
    if (motion != null && motion.isNotEmpty) {
      next = next.copyWith(
        motion: uiEnumOr(UiMotionMode.values, motion, next.motion),
      );
    }
    return next;
  }

  ThemeData _themeDataFor(UiThemeSeeds seeds) {
    if (_cachedSeeds == seeds && _cachedThemeData != null) {
      return _cachedThemeData!;
    }
    _cachedSeeds = seeds;
    return _cachedThemeData = seeds.toThemeData();
  }

  Future<void> _selectWorkspaceBrain(
    IntoChatOSUiClient client,
    String targetBrain,
  ) async {
    try {
      await client.selectSessionBrain(targetBrain);
      if (mounted) await _selectBrain(targetBrain, reconnect: true);
    } catch (_) {
      if (mounted) _toast('Could not switch workspace.', tone: UiTone.error);
    }
  }

  Widget _buildActiveShellSurface() {
    if (IntoChatOSHostEnv.isCompanionOrbWindow) {
      return const FloatingCompanionWindow();
    }
    if (IntoChatOSHostEnv.isStandaloneConsoleWindow) {
      return StandaloneConsoleWindow(
        onSubmit: (text) => unawaited(
          _activationRouter.launchOrFocusApp('chat', openInput: text),
        ),
        onDismiss: () => const DesktopWindowBridge().closeWindow('console'),
      );
    }
    final standaloneApp =
        widget.standaloneWindowApp ?? IntoChatOSHostEnv.cliWindowApp;
    if (standaloneApp != null && standaloneApp.trim().isNotEmpty) {
      return _buildStandaloneSurface(standaloneApp.trim());
    }
    if (!_isDesktopRoot) {
      return UiFadeThroughTransition(
        contentKey: '$_rootName:$_surfaceReloadEpoch',
        child: ViewHost(
          key: ValueKey('$_rootName:$_surfaceReloadEpoch'),
          kind: _renderKind,
          name: _rootName!,
        ),
      );
    }
    return _buildHostChatFirstShell();
  }

  Widget _buildStandaloneSurface(String appId) {
    final cliUri = IntoChatOSHostEnv.cliWindowUri?.trim();
    final viewportUri = (cliUri != null && cliUri.isNotEmpty)
        ? cliUri
        : AppSurfaceFactory.defaultViewportUriFor(appId, brainId: _brain!);
    return AppSurfaceFactory.build(
      windowId: 'standalone:$appId',
      appId: appId,
      viewportUri: viewportUri,
      session: _session!,
      router: _activationRouter,
      onLaunchApp: (nextAppId, {openInput}) => unawaited(
        _activationRouter.launchOrFocusApp(nextAppId, openInput: openInput),
      ),
      keyPrefix: 'standalone',
    );
  }

  bool get _useLiveDesktopShell {
    final mode =
        widget.shellModeOverride ?? IntoChatOSHostEnv.resolveShellMode();
    if (mode == ShellMode.sovereignBareMetal) return true;
    const isWeb = bool.fromEnvironment('dart.library.js_interop');
    return isWeb && Uri.base.queryParameters['shell'] == 'desktop';
  }

  Widget _buildHostChatFirstShell() {
    final client = widget.programmingClient;
    final onSelectBrain = client != null
        ? (String targetBrain) => _selectWorkspaceBrain(client, targetBrain)
        : null;
    final onOpenProfile = client != null
        ? () => unawaited(_tool('profile'))
        : null;
    final onDownloadApps = client != null
        ? () => unawaited(_tool('downloads'))
        : null;
    final onSaveBrain = _isGuestSession ? _triggerSaveGuestBrain : null;
    final onSignOut = !_isGuestSession && widget.onSwitchAccount != null
        ? () => unawaited(_tool('switch'))
        : null;
    if (_useLiveDesktopShell) {
      return LiveDesktopShell(
        key: ValueKey('host-live-shell:$_rootName'),
        activationRouter: _activationRouter,
        onTogglePalette: () => _update(() => _paletteOpen = !_paletteOpen),
        isGuest: _isGuestSession,
        onSelectBrain: onSelectBrain,
        onOpenProfile: onOpenProfile,
        onDownloadApps: onDownloadApps,
        onSaveBrain: onSaveBrain,
        onSignOut: onSignOut,
      );
    }
    return ChatFirstShell(
      key: ValueKey('host-shell:$_rootName'),
      activationRouter: _activationRouter,
      onTogglePalette: () => _update(() => _paletteOpen = !_paletteOpen),
      isGuest: _isGuestSession,
      onSelectBrain: onSelectBrain,
      onOpenProfile: onOpenProfile,
      onDownloadApps: onDownloadApps,
      onSaveBrain: onSaveBrain,
      onSignOut: onSignOut,
    );
  }
}
