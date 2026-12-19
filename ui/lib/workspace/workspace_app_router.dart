part of 'workspace_app.dart';

extension _WorkspaceAppRouter on WorkspaceAppState {
  NavigationCoordinator _createNavigationCoordinator() => NavigationCoordinator(
    onFocusWindow: (target) async {
      if (_activationRouter.isRecordingNavigation) return;
      await _activationRouter.launchOrFocusApp(target, recordHistory: false);
    },
    onNavigate: (entry) async {
      if (_activationRouter.isRecordingEntry(entry)) return;
      final uri = entry.targetUri;
      if (uri.startsWith('os://')) {
        await _activationRouter.activate(
          OpenWindowActivation(uri: uri),
          recordHistory: false,
        );
      } else {
        await _activationRouter.launchOrFocusApp(uri, recordHistory: false);
      }
    },
  );

  ShellActivationRouter _createActivationRouter() => ShellActivationRouter(
    navigationCoordinator: _navigationCoordinator,
    readState: () => ShellRoutingState(
      currentBrain: _brain,
      isDesktopRoot: _isDesktopRoot,
      hasExplicitRoot: _hasExplicitRoot,
      activationApp: _activationApp,
      rootName: _rootName,
      focusedNeuron: _focusedNeuron,
    ),
    sendAct: (brain, event) {
      final client = widget.programmingClient;
      if (client == null) return Future<Object?>.value(null);
      return client.uiEvent(brain, event);
    },
    requestApp: (brain, app, operation, input) async {
      final client = widget.programmingClient;
      if (client == null) return;
      await client.requestApp(brain, app, operation, input);
    },
    listBrainIds: () async {
      final client = widget.programmingClient;
      if (client == null) return const [];
      return [for (final entry in await client.listBrains()) entry.id];
    },
    selectBrain: (brain, {show}) => _selectBrain(brain, show: show),
    onSwitchAccount: () async => await widget.onSwitchAccount?.call(),
    onReconnect: _reconnect,
    onAppLifecycle: (brain, activation) async {
      final client = widget.programmingClient;
      if (client == null) return;
      final changingBrain = brain != _brain;
      final result = await runAppActivation(
        activation.toWireMap(brainId: brain),
        client.jsonRequest,
      );
      if (!mounted) return;
      if (!changingBrain) unawaited(_readKnownApps(brain));
      if (result.toast.isNotEmpty) _toast(result.toast, tone: result.tone);
      if (result.reopen case final String reopen) {
        await _activate(
          WorkspaceAppActivation(
            brainId: brain,
            application: 'apps',
            operation: 'open',
            input: reopen,
            hasNavigationPayload: true,
          ),
        );
      }
      if (result.open case final String open) {
        await _activate(
          WorkspaceAppActivation(
            brainId: brain,
            application: open,
            operation: 'open',
          ),
        );
      }
    },
    onOpenConnections: (brain, activation) {
      final client = widget.programmingClient;
      if (client == null || !mounted) return;
      final wireAction = activation.toWireMap(brainId: brain);
      showDialog<void>(
        context: _navigator.currentContext!,
        builder: (_) => Dialog(
          child: SizedBox(
            width: 560,
            height: 520,
            child: ConnectWindow(
              initialConnectorId: activation.connectorId,
              initialConnectionId: connectWindowConnectionId(wireAction),
              request: (path, {body}) =>
                  client.workspaceConnectionsRequest(brain, path, body: body),
              connectorRequest: (path, {body}) =>
                  client.connectorRequest(brain, path, body: body),
              windowsRequest: (path, {body}) =>
                  client.workspaceWindowsRequest(brain, path, body: body),
              onOpen: widget.onOpenUrl,
            ),
          ),
        ),
      );
    },
    onSaveBrain: _triggerSaveGuestBrain,
    onOpenSecretVault: (brain, activation) {
      final store = _session?.storeSecret;
      final navigatorContext = _navigator.currentContext;
      if (store == null || navigatorContext == null || !mounted) return;
      showDialog<void>(
        context: navigatorContext,
        builder: (_) => Dialog(
          child: SecretVaultSheet(
            store: store,
            initialName: activation.name,
            initialLabel: activation.label,
            onClaimRequired: _triggerSaveGuestBrain,
          ),
        ),
      );
    },
    onShowNeuron: (brain, neuron) async {
      final client = widget.programmingClient;
      if (client == null) return;
      final snap = await client.showNeuron(
        brain,
        neuron,
        const Uuid().v4(),
        _workspaceSnapshot?.revision ?? 0,
      );
      if (mounted) {
        _update(() {
          _departureRefusal = null;
          _workspaceSnapshot = snap;
          _focusedNeuron = snap.path.isNotEmpty ? snap.path.last : neuron;
        });
      }
    },
    onSwitchExplicitSurface: (brain, app, neuron) {
      if (!mounted) return;
      _update(() {
        _departureRefusal = null;
        _rootName = '$brain/apps/$app/view';
        _renderKind = 'view';
        _focusedNeuron = neuron;
        _surfaceReloadEpoch++;
      });
    },
    onDepartureRefused: (refusal) {
      if (!mounted) return;
      _update(() {
        _departureRefusal = refusal;
        _surfaceReloadEpoch++;
      });
    },
    onRegisterKnownApp: (normApp) {
      if (!_knownApps.contains(normApp)) {
        final next = {..._knownApps, normApp};
        _session?.updateInstalledApps(next);
        if (mounted) _update(() => _knownApps = next);
      }
    },
    onToast: _toast,
    isMounted: () => mounted,
  );

  void _syncSession(String brain, {required bool isDesktopRoot}) {
    final client = widget.programmingClient;
    if (client == null) return;
    final existing = _session;
    if (existing == null) {
      _session = BrainSessionController(
        brainId: brain,
        client: client,
        installedApps: _knownApps,
        onActivate: (action) => unawaited(_activate(action)),
        onDesktopActionError: (error) {
          if (mounted) {
            final friendly = FriendlyErrorFormatter.format(
              error,
              action: 'update the desktop',
            );
            _toast(friendly.summary, tone: UiTone.error);
          }
        },
        desktopEnabled: isDesktopRoot,
      );
    } else {
      existing.switchBrain(brain, desktopEnabled: isDesktopRoot);
      existing.updateInstalledApps(_knownApps);
    }
  }

  Future<void> _readKnownApps(String brain) async {
    try {
      final installed = await widget.programmingClient!.listInstalledApps(
        brain,
      );
      if (mounted && (_brain == null || _brain == brain)) {
        final next = knownAppsFor([
          for (final app in installed) app.id,
          for (final tile
              in _session?.projection?.tiles ?? const <DesktopAppTile>[])
            tile.id,
        ]);
        _session?.updateInstalledApps(next);
        _update(() => _knownApps = next);
      }
    } catch (_) {}
  }

  Future<void> _activate(ShellActivation activation) async {
    if (widget.programmingClient == null) return;
    await _activationRouter.activate(activation);
  }

  Future<void> _activateWire(Map<String, dynamic> action) async {
    if (widget.programmingClient == null) return;
    await _activationRouter.activateWire(action);
  }
}
