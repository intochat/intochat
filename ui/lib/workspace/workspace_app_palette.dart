part of 'workspace_app.dart';

extension _WorkspaceAppPalette on WorkspaceAppState {
  bool _handleGlobalPaletteKey(KeyEvent event) {
    if (!mounted || event is! KeyDownEvent) return false;
    final hw = HardwareKeyboard.instance;
    final ctrlOrMeta = hw.isControlPressed || hw.isMetaPressed;
    if (ctrlOrMeta &&
        !hw.isAltPressed &&
        event.logicalKey == LogicalKeyboardKey.keyK) {
      _update(() => _paletteOpen = !_paletteOpen);
      return true;
    }
    if (!ctrlOrMeta &&
        !hw.isAltPressed &&
        event.logicalKey == LogicalKeyboardKey.slash &&
        !_paletteOpen &&
        !_isEditableTextFocused()) {
      _update(() => _paletteOpen = true);
      return true;
    }
    return false;
  }

  bool _isEditableTextFocused() {
    final focusContext = FocusManager.instance.primaryFocus?.context;
    if (focusContext == null) return false;
    if (focusContext.widget is EditableText) return true;
    return focusContext.findAncestorWidgetOfExactType<EditableText>() != null;
  }

  List<SmartAppTileSpec> _paletteAppSpecs(Color fallbackAccent) {
    final byId = <String, SmartAppTileSpec>{};
    final projectedTiles = _session?.projection?.tiles ?? const [];
    for (final tile in projectedTiles) {
      final id = normalizeOsAppId(tile.id);
      if (id.isEmpty || developerHiddenAppIds.contains(id)) continue;
      final iconSpec = iconSpecForKnownApp(id);
      byId[id] = SmartAppTileSpec(
        id: id,
        name: tile.title.trim().isNotEmpty
            ? tile.title.trim()
            : _titleForAppId(id),
        category: calmSurfaceForApp(id),
        icon: iconSpec.icon,
        color: uiAccentColor(iconSpec.accentHex) ?? fallbackAccent,
        neuronUri: AppSurfaceFactory.defaultViewportUriFor(
          id,
          brainId: _brain ?? 'local',
        ),
        accentHex: iconSpec.accentHex,
      );
    }
    for (final rawId in <String>[...compiledOsAppIds, ..._knownApps]) {
      final id = normalizeOsAppId(rawId);
      if (id.isEmpty ||
          developerHiddenAppIds.contains(id) ||
          byId.containsKey(id)) {
        continue;
      }
      final iconSpec = iconSpecForKnownApp(id);
      byId[id] = SmartAppTileSpec(
        id: id,
        name: _titleForAppId(id),
        category: craftStudioAppIds.contains(id)
            ? 'Studio'
            : calmSurfaceForApp(id),
        icon: iconSpec.icon,
        color: uiAccentColor(iconSpec.accentHex) ?? fallbackAccent,
        neuronUri: AppSurfaceFactory.defaultViewportUriFor(
          id,
          brainId: _brain ?? 'local',
        ),
        accentHex: iconSpec.accentHex,
      );
    }
    return byId.values.toList(growable: false);
  }

  static String _titleForAppId(String id) => id
      .split(RegExp(r'[-_.]'))
      .where((p) => p.isNotEmpty)
      .map((p) => '${p[0].toUpperCase()}${p.substring(1)}')
      .join(' ');

  Widget _buildCommandPalette(UiThemeSeeds activeSeeds) => CommandPalette(
    apps: _paletteAppSpecs(activeSeeds.accent),
    isDarkMode: activeSeeds.brightness == Brightness.dark,
    reducedMotion: store.settings.reducedMotion,
    onClose: () => _update(() => _paletteOpen = false),
    onJoinCall: () => unawaited(_promptJoinCall()),
    onLaunchApp: (appId) {
      if (appId == 'settings') {
        unawaited(_activate(WorkspaceAppActivation.settings()));
      } else {
        unawaited(
          _activate(
            WorkspaceAppActivation(application: appId, operation: 'open'),
          ),
        );
      }
    },
    onOpenInNewWindow: (appId) => unawaited(_openAppInNewNativeWindow(appId)),
    onAskIno: (prompt) => unawaited(
      _activate(
        WorkspaceAppActivation(
          application: 'ino',
          operation: 'send',
          input: prompt,
        ),
      ),
    ),
    onToggleDarkMode: () {
      final nextDark = activeSeeds.brightness != Brightness.dark;
      store.settings.theme = nextDark ? 'dark' : 'light';
      unawaited(store.save());
      _update(() => _themeMode = nextDark ? ThemeMode.dark : ThemeMode.light);
    },
    onToggleReducedMotion: () {
      store.settings.reducedMotion = !store.settings.reducedMotion;
      unawaited(store.save());
      _update(() {});
    },
    onStartVoiceRecord: () => unawaited(
      _activate(
        const WorkspaceAppActivation(application: 'notes', operation: 'record'),
      ),
    ),
    onSwitchMascot: (mascotId) => unawaited(
      _activate(
        WorkspaceAppActivation(
          application: 'settings',
          operation: 'mascot',
          input: mascotId,
        ),
      ),
    ),
    onToggleCompanion: () => unawaited(
      _activate(
        const WorkspaceAppActivation(
          application: 'settings',
          operation: 'toggle-companion',
        ),
      ),
    ),
    onCheckForUpdates: () => unawaited(
      _activate(
        const WorkspaceAppActivation(
          application: 'settings',
          operation: 'check-updates',
        ),
      ),
    ),
    onAttachFileToChat: (path) => unawaited(
      _activate(
        WorkspaceAppActivation(
          application: 'ino',
          operation: 'attach',
          input: path,
        ),
      ),
    ),
    onInstallPackage: (target) => unawaited(
      _activate(
        WorkspaceAppActivation(
          application: 'marketplace',
          operation: 'install',
          input: target.slug,
        ),
      ),
    ),
    onCycleBarLayout: () {
      final next =
          BarLayout.values[(_barLayout.index + 1) % BarLayout.values.length];
      _update(() => _barLayout = next);
      if (_session case final session?) {
        unawaited(_persistBarLayout(session, next));
      }
    },
    activeDensity: activeSeeds.density,
    onSelectDensity: setOsDensity,
  );

  Future<void> _openAppInNewNativeWindow(String appId) async {
    final uri = AppSurfaceFactory.defaultViewportUriFor(
      appId,
      brainId: _brain ?? 'local',
    );
    final opened = await const DesktopWindowBridge().openWindow(
      appId: appId,
      title: _titleForAppId(appId),
      uri: uri,
    );
    if (!opened && mounted) {
      await _activate(
        WorkspaceAppActivation(application: appId, operation: 'open'),
      );
    }
  }
}
