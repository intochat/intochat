part of 'brain_session_controller.dart';

({String? conversationId, String? hostBrain, String? roomId, bool video})
_parseIncomingCallActionUrlImpl(String? actionUrl) {
  if (actionUrl == null || actionUrl.trim().isEmpty) {
    return (conversationId: null, hostBrain: null, roomId: null, video: false);
  }
  final uri = Uri.tryParse(actionUrl.trim());
  final rawArgs = uri?.queryParameters['args'];
  if (rawArgs == null || rawArgs.isEmpty) {
    return (conversationId: null, hostBrain: null, roomId: null, video: false);
  }
  try {
    final decoded = jsonDecode(rawArgs);
    if (decoded is! Map) {
      return (
        conversationId: null,
        hostBrain: null,
        roomId: null,
        video: false,
      );
    }
    final conv = (decoded['conversationId'] as String?)?.trim();
    final roomId = (decoded['roomId'] as String?)?.trim();
    final video = decoded['video'] == true;
    final explicitHost = (decoded['hostBrain'] as String?)?.trim();
    String? hostBrain = (explicitHost != null && explicitHost.isNotEmpty)
        ? explicitHost
        : null;
    if (hostBrain == null && conv != null && conv.contains('/')) {
      final firstSlash = conv.indexOf('/');
      if (firstSlash > 0) {
        hostBrain = conv.substring(0, firstSlash);
      }
    }
    return (
      conversationId: (conv != null && conv.isNotEmpty) ? conv : null,
      hostBrain: hostBrain,
      roomId: (roomId != null && roomId.isNotEmpty) ? roomId : null,
      video: video,
    );
  } catch (_) {
    return (conversationId: null, hostBrain: null, roomId: null, video: false);
  }
}

extension BrainSessionCatalogExtension on BrainSessionController {
  OsNotificationItem? get activeIncomingCallNotification {
    final cutoff = DateTime.now().toUtc().subtract(const Duration(minutes: 5));
    for (final item in _notifications) {
      if (!item.read &&
          item.category == 'messenger.call' &&
          !_dismissedCallNotifications.contains(item.id) &&
          item.createdUtc.toUtc().isAfter(cutoff)) {
        return item;
      }
    }
    return null;
  }

  void dismissIncomingCallNotification(String id) {
    _dismissedCallNotifications.add(id);
    markNotificationRead(id);
  }

  List<SmartAppTileSpec> get launcherApps {
    _ensureCatalog();
    return _launcherApps;
  }

  List<SmartAppTileSpec> get dockApps {
    _ensureCatalog();
    return _dockApps;
  }

  Map<String, SmartAppTileSpec> get catalogById {
    _ensureCatalog();
    return _catalogById;
  }

  String titleForAppId(String appId) {
    final normalized = appId.trim().toLowerCase();
    if (catalogById[normalized] case final spec? when spec.name.isNotEmpty) {
      return spec.name;
    }
    return IcAppIcon.humanizeAppTitle(appId);
  }

  void _invalidateCatalog() {
    _catalogDirty = true;
  }

  void _ensureCatalog() {
    if (!_catalogDirty) return;
    _catalogDirty = false;
    final brain = _brainId.isEmpty ? 'local' : _brainId;
    final proj = _projection;
    final tiles = proj?.tiles ?? const <DesktopAppTile>[];
    final windows = proj?.windows ?? const <DesktopWindowProjection>[];
    final pins = proj?.pins ?? const <String>[];

    final launcher = <SmartAppTileSpec>[];
    final launcherSeen = <String>{};
    for (final tile in tiles) {
      final norm = tile.id.toLowerCase();
      if (norm.isNotEmpty && launcherSeen.add(norm)) {
        launcher.add(SmartAppTileSpec.fromProjectionTile(tile, brain: brain));
      }
    }
    for (final w in windows) {
      final norm = w.appId.toLowerCase();
      if (norm.isNotEmpty && launcherSeen.add(norm)) {
        launcher.add(
          SmartAppTileSpec.fromIconSpec(
            w.appId,
            titleOverride: w.title,
            brain: brain,
          ),
        );
      }
    }
    for (final id in [...pins, ..._installedApps]) {
      final norm = id.trim().toLowerCase();
      if (norm.isNotEmpty && launcherSeen.add(norm)) {
        launcher.add(SmartAppTileSpec.fromIconSpec(norm, brain: brain));
      }
    }

    final byId = <String, SmartAppTileSpec>{
      for (final spec in launcher) spec.id.toLowerCase(): spec,
    };

    final dockSeen = <String>{};
    final dock = <SmartAppTileSpec>[];
    for (final spec in launcher) {
      if (spec.dock != null && dockSeen.add(spec.id.toLowerCase())) {
        dock.add(spec);
      }
    }
    for (final pin in pins) {
      final norm = pin.toLowerCase();
      if (dockSeen.add(norm)) {
        dock.add(
          byId[norm] ?? SmartAppTileSpec.fromIconSpec(pin, brain: brain),
        );
      }
    }
    for (final spec in launcher) {
      if (spec.appKind == 'unit' && dockSeen.add(spec.id.toLowerCase())) {
        dock.add(spec);
      }
    }
    for (final w in windows) {
      final norm = w.appId.toLowerCase();
      if (dockSeen.add(norm)) {
        dock.add(
          byId[norm] ??
              SmartAppTileSpec.fromIconSpec(
                w.appId,
                titleOverride: w.title,
                brain: brain,
              ),
        );
      }
    }

    _launcherApps = List<SmartAppTileSpec>.unmodifiable(launcher);
    _dockApps = List<SmartAppTileSpec>.unmodifiable(dock);
    _catalogById = Map<String, SmartAppTileSpec>.unmodifiable(byId);
  }

  bool knowsApp(String app) {
    final norm = app.trim().toLowerCase();
    if (norm.isEmpty) return false;
    if (_knowsAppOverride != null &&
        (_knowsAppOverride(app) || _knowsAppOverride(norm))) {
      return true;
    }
    if (_installedApps.contains(norm) || isFoldedApp(norm)) return true;
    final proj = _projection;
    if (proj != null) {
      for (final tile in proj.tiles) {
        if (tile.id.toLowerCase() == norm) return true;
      }
      for (final win in proj.windows) {
        if (win.appId.toLowerCase() == norm) return true;
      }
      for (final pin in proj.pins) {
        if (pin.toLowerCase() == norm) return true;
      }
    }
    return false;
  }

  void updateInstalledApps(Iterable<String> apps) {
    final next = {for (final a in apps) a.toLowerCase()};
    if (next.length == _installedApps.length &&
        next.every(_installedApps.contains)) {
      return;
    }
    _installedApps = next;
    _invalidateCatalog();
    _notify();
  }

  void switchBrain(String nextBrainId, {bool? desktopEnabled}) {
    if (_disposed) return;
    final nextDesktop = desktopEnabled ?? _desktopEnabled;
    if (nextBrainId == _brainId && nextDesktop == _desktopEnabled) return;
    final brainChanged = nextBrainId != _brainId;
    if (brainChanged) {
      _epoch++;
      _teardownDesktopSubscriptions();
      _resetDesktopState();
      _brainId = nextBrainId;
    }
    _desktopEnabled = nextDesktop;
    if (_desktopEnabled && (brainChanged || _desktopSub == null)) {
      _startDesktopSubscriptions();
    } else if (!_desktopEnabled) {
      _epoch++;
      _teardownDesktopSubscriptions();
      _resetDesktopState();
    }
    _notify();
  }

  void enableDesktopSession(bool enabled, {bool notify = true}) {
    if (_disposed || enabled == _desktopEnabled) return;
    _desktopEnabled = enabled;
    if (enabled) {
      _startDesktopSubscriptions();
    } else {
      _epoch++;
      _teardownDesktopSubscriptions();
      _resetDesktopState();
      if (notify) _notify();
    }
  }
}
