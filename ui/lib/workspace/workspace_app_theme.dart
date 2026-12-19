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
    final baseSeeds = _hasCustomThemeSeeds
        ? _themeSeeds
        : _presetOverride != null
        ? UiThemeSeeds.forPreset(
            _presetOverride!,
            brightness: effectiveBrightness,
            density: localDensity,
          )
        : UiThemeSeeds.fromStoredTheme(
            effectiveTheme,
            brightness: effectiveBrightness,
            density: localDensity,
          );
    final seeds = _withRemoteAppearance(baseSeeds);
    return store.settings.reducedMotion
        ? seeds.copyWith(motion: UiMotionMode.reduced)
        : seeds;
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

  Widget _menu() {
    final client = widget.programmingClient;
    final session = _session;
    Widget buildButton() => AccountProfileButton(
      displayName: session?.profileDisplayName ?? client?.displayName,
      email: client?.email,
      avatarUrl: session?.profileAvatarUrl ?? client?.avatarUrl,
      principalId: client?.principalId,
      activeBrainId: _brain ?? client?.defaultBrainId,
      isGuest: _isGuestSession,
      loadBrains: client?.listBrains,
      onSelectBrain: client != null
          ? (targetBrain) async {
              try {
                await client.selectSessionBrain(targetBrain);
                if (mounted) {
                  await _selectBrain(targetBrain, reconnect: true);
                }
              } catch (_) {
                if (mounted) {
                  _toast('Could not switch workspace.', tone: UiTone.error);
                }
              }
            }
          : null,
      onOpenProfile: client != null ? () => unawaited(_tool('profile')) : null,
      onOpenSettings: () => unawaited(_tool('preferences')),
      onOpenApiKeys: () => unawaited(_tool('api-keys')),
      onOpenPalette: () => unawaited(_tool('palette')),
      onDownloadApps: client != null
          ? () => unawaited(_tool('downloads'))
          : null,
      onSaveBrain: _isGuestSession ? _triggerSaveGuestBrain : null,
      onSignOut: !_isGuestSession && widget.onSwitchAccount != null
          ? () => unawaited(_tool('switch'))
          : null,
    );
    if (session == null) return buildButton();
    return ListenableBuilder(
      listenable: session,
      builder: (_, _) => buildButton(),
    );
  }

  Widget _buildActiveShellSurface() {
    final standaloneApp =
        widget.standaloneWindowApp ?? IntoChatOSHostEnv.cliWindowApp;
    if (standaloneApp != null && standaloneApp.trim().isNotEmpty) {
      final appId = standaloneApp.trim();
      return AppSurfaceFactory.build(
        windowId: 'standalone:$appId',
        appId: appId,
        viewportUri: AppSurfaceFactory.defaultViewportUriFor(
          appId,
          brainId: _brain!,
        ),
        session: _session!,
        router: _activationRouter,
        onLaunchApp: (nextAppId, {openInput}) => unawaited(
          _activationRouter.launchOrFocusApp(nextAppId, openInput: openInput),
        ),
        keyPrefix: 'standalone',
      );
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

    final shellMode =
        widget.shellModeOverride ?? IntoChatOSHostEnv.resolveShellMode();
    if (shellMode == ShellMode.hostOs) {
      return HostChatFirstShell(
        key: ValueKey('host-shell:$_rootName'),
        activationRouter: _activationRouter,
        onTogglePalette: () => _update(() => _paletteOpen = !_paletteOpen),
        restorePreviousWindowsOnStartup:
            store.settings.restorePreviousWindowsOnStartup,
      );
    }

    return LiveDesktopShell(
      key: ValueKey('desktop-shell:$_rootName'),
      barLayout: _barLayout,
      desktopTone: _desktopTone,
      showBarNotifications: _showBarNotifications,
      showBarCompute: _showBarCompute,
      showBarClock: _showBarClock,
      paletteOpen: _paletteOpen,
      onTogglePalette: () => _update(() => _paletteOpen = !_paletteOpen),
      onCycleBarLayout: () {
        final next =
            BarLayout.values[(_barLayout.index + 1) % BarLayout.values.length];
        _update(() => _barLayout = next);
        if (_session case final session?) {
          unawaited(_persistBarLayout(session, next));
        }
      },
      onOpenCompute: () => unawaited(_tool('compute')),
      profileMenu: _menu(),
      isGuest: _isGuestSession,
      guestRemaining: _guestRemaining,
      onSaveBrain: _triggerSaveGuestBrain,
      activationRouter: _activationRouter,
      navigationCoordinator: _navigationCoordinator,
    );
  }
}
