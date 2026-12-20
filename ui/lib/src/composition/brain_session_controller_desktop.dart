part of 'brain_session_controller.dart';

const Set<String> _workspaceCommandOps = <String>{
  'open',
  'desktop.open',
  'settings',
  'desktop.settings',
  'focus',
  'desktop.focus',
  'close',
  'desktop.close',
  'close-app',
  'desktop.close-app',
  'tab',
  'desktop.tab',
  'newtab',
  'desktop.newtab',
  'pin',
  'desktop.pin',
  'unpin',
  'desktop.unpin',
  'favourite',
  'desktop.favourite',
  'narrow',
  'desktop.narrow',
  'widget-open',
  'desktop.widget-open',
  'widget-close',
  'desktop.widget-close',
  'auto-arrange',
  'desktop.auto-arrange',
};

extension BrainSessionDesktopExtension on BrainSessionController {
  Future<void> dispatchDesktopSignal(
    String signal, [
    Map<String, Object?>? args,
  ]) async {
    final epoch = _epoch;
    try {
      final client = _client;
      if (_onActionOverride != null) {
        await sendAction(
          ActAction(
            neuron: '$_brainId/apps/desktop',
            target: '.',
            signal: signal,
            args: args,
          ),
        );
      } else if (client != null) {
        final normalized = signal.trim().toLowerCase();
        final operation = _workspaceCommandOps.contains(normalized)
            ? signal
            : (normalized.startsWith('desktop.') ? signal : 'desktop.$signal');
        await client.workspaceCommand(
          _brainId,
          operation: operation,
          appId: (args?['app'] ?? args?['appId']) as String?,
          windowId: args?['windowId'] as String?,
          target: args?['target'] as String?,
          tabIndex: args?['tabIndex'] as int?,
          pinned: args?['pinned'] as bool?,
        );
      }
      if (!_disposed && epoch == _epoch) {
        await reloadDesktop();
      }
    } catch (error) {
      if (!_disposed && epoch == _epoch) {
        unawaited(reloadDesktop());
        _onDesktopActionErrorCallback?.call(error);
      }
    }
  }

  Future<void> openApp(String appId) => appId == 'settings'
      ? dispatchDesktopSignal('desktop.settings')
      : dispatchDesktopSignal('desktop.open', {'app': appId});

  Future<void> focusWindow(String windowId) =>
      dispatchDesktopSignal('desktop.focus', {'windowId': windowId});

  Future<void> closeWindow(String windowId, {int? tabIndex}) =>
      dispatchDesktopSignal('desktop.close', {
        'target': tabIndex != null ? '$windowId/$tabIndex' : windowId,
      });

  Future<void> closeApp(String appId) =>
      dispatchDesktopSignal('desktop.close-app', {'app': appId});

  Future<void> selectTab(String windowId, int tabIndex) =>
      dispatchDesktopSignal('desktop.tab', {'target': '$windowId/$tabIndex'});

  Future<void> newTab([String? windowId]) => dispatchDesktopSignal(
    'desktop.newtab',
    windowId == null ? null : {'windowId': windowId},
  );

  Future<void> toggleFavourite(String windowId) =>
      dispatchDesktopSignal('desktop.favourite', {'windowId': windowId});

  Future<void> pinApp(String appId) =>
      dispatchDesktopSignal('desktop.pin', {'appId': appId, 'pinned': true});

  Future<void> unpinApp(String appId) =>
      dispatchDesktopSignal('desktop.unpin', {'appId': appId});

  Future<void> openWidget(String widgetId) =>
      dispatchDesktopSignal('desktop.widget-open', {'widget': widgetId});

  Future<void> closeWidget(String widgetId) =>
      dispatchDesktopSignal('desktop.widget-close', {'widget': widgetId});

  Future<void> autoArrangeDesktop() =>
      dispatchDesktopSignal('desktop.auto-arrange');

  Future<void> setCompanionMascot(String mascotId) async {
    final client = _client;
    if (client == null || _disposed) return;
    final epoch = _epoch;
    try {
      await client.setCompanionMascot(_brainId, mascotId);
      if (!_disposed && epoch == _epoch) {
        await reloadDesktop();
      }
    } catch (error) {
      if (!_disposed && epoch == _epoch) {
        _onDesktopActionErrorCallback?.call(error);
      }
    }
  }

  Future<void> setCompanionEnabled(bool enabled) async {
    final client = _client;
    if (client == null || _disposed) return;
    final epoch = _epoch;
    try {
      await client.setCompanionEnabled(_brainId, enabled);
      if (!_disposed && epoch == _epoch) {
        await reloadDesktop();
      }
    } catch (error) {
      if (!_disposed && epoch == _epoch) {
        _onDesktopActionErrorCallback?.call(error);
      }
    }
  }

  Future<void> requestShellOperation(
    String app,
    String operation,
    String input,
  ) async {
    final scope = app == 'desktop' || app == 'settings' ? app : 'window';
    if (!desktopShellOperationAllowed(scope, operation)) return;
    if (scope == 'window' && !knowsApp(app)) return;
    final epoch = _epoch;
    try {
      await requestApp(app, operation, input);
      if (!_disposed && epoch == _epoch) {
        await reloadDesktop();
      }
    } catch (error) {
      if (!_disposed && epoch == _epoch) {
        unawaited(reloadDesktop());
        _onDesktopActionErrorCallback?.call(error);
      }
    }
  }

  void _startDesktopSubscriptions() {
    final epoch = _epoch;
    unawaited(reloadDesktop());
    _subscribeDesktop(epoch);
    _subscribeSettings(epoch);
    _subscribeProfile(epoch);
    _subscribeNotifications(epoch);
    unawaited(loadNotifications(notifyStart: false));
    unawaited(loadCompute(notifyStart: false));
  }

  void _teardownDesktopSubscriptions() {
    _desktopSub?.cancel();
    _desktopSub = null;
    _desktopReopen?.cancel();
    _desktopReopen = null;
    _settingsSub?.cancel();
    _settingsSub = null;
    _profileSub?.cancel();
    _profileSub = null;
    _presenceSub?.cancel();
    _presenceSub = null;
    _presenceReopen?.cancel();
    _presenceReopen = null;
    _notificationsSub?.cancel();
    _notificationsSub = null;
  }

  void _resetDesktopState() {
    _projection = null;
    _desktopError = null;
    _desktopLoading = false;
    _desktopReloadAgain = false;
    _invalidateCatalog();
    _smart = false;
    _presenceState = null;
    _notifications = const [];
    _unreadNotifications = 0;
    _notificationsLoaded = false;
    _notificationsLoading = false;
    _dismissedCallNotifications.clear();
    _computeSummary = null;
    _computeLoaded = false;
    _computeLoading = false;
    _brainTelemetry = null;
    _brainTelemetryBrainId = null;
    _profileDisplayName = null;
    _profileAvatarUrl = null;
    _profileHandle = null;
  }

  void _subscribeDesktop(int epoch) {
    _desktopSub?.cancel();
    _desktopSub = null;
    if (!hasNodeWatch) return;
    final stream = _watchNodeOverride != null
        ? watchNode('screen', '$_brainId/app.desktop/default')
        : watchNode('os.workspace', 'main');
    _desktopSub = stream.listen(
      (_) {
        if (!_disposed && epoch == _epoch) unawaited(reloadDesktop());
      },
      onError: (Object _) => _scheduleDesktopReopen(epoch),
      onDone: () => _scheduleDesktopReopen(epoch),
    );
  }

  void _scheduleDesktopReopen(int epoch) {
    if (_disposed || epoch != _epoch || _desktopReopen != null) return;
    _desktopReopen = Timer(reconnectDelay, () {
      _desktopReopen = null;
      if (_disposed || epoch != _epoch) return;
      unawaited(reloadDesktop());
      _subscribeDesktop(epoch);
    });
  }

  Future<void> reloadDesktop() async {
    if (_disposed) return;
    if (_desktopLoading) {
      _desktopReloadAgain = true;
      return;
    }
    _desktopLoading = true;
    try {
      do {
        _desktopReloadAgain = false;
        final epoch = _epoch;
        final brain = _brainId;
        try {
          final projection = await _fetchProjection(brain);
          if (!_disposed && epoch == _epoch) {
            _projection = projection;
            _desktopError = null;
            _invalidateCatalog();
            _notify();
          }
        } catch (error) {
          if (!_disposed && epoch == _epoch && _projection == null) {
            _desktopError = error;
            _notify();
          }
        }
      } while (!_disposed && _desktopReloadAgain);
    } finally {
      _desktopLoading = false;
    }
  }

  Future<DesktopShellProjection> _fetchProjection(String brain) {
    if (_loadProjectionOverride != null) {
      return _loadProjectionOverride(brain);
    }
    final client = _client;
    if (client == null) {
      return Future.value(const DesktopShellProjection());
    }
    return client.readDesktopProjection(brain);
  }
}
