part of 'workspace_app.dart';

extension _WorkspaceAppSession on WorkspaceAppState {
  Future<void> _openLink(Uri location, ShellActivation activation) async {
    await _activate(activation);
    if (!mounted) return;
    final route = location.fragment.startsWith('/')
        ? Uri.parse(location.fragment)
        : location;
    WidgetsBinding.instance.addPostFrameCallback((_) {
      if (mounted) {
        unawaited(
          SystemNavigator.routeInformationUpdated(uri: route, replace: true),
        );
      }
    });
    WidgetsBinding.instance.scheduleFrame();
  }

  Future<void> _start() async {
    await store.load();
    final client = widget.programmingClient;
    if (client == null || !mounted) return;
    try {
      final brain = client.defaultBrainId;
      if (brain == null) throw StateError('No brain selected.');
      await _selectBrain(brain);
      if (!mounted) return;
      _ready = true;
      final location = _pendingLocation;
      _pendingLocation = null;
      if (callInviteCodeFromUri(location) case final inviteCode?) {
        _handleCallInviteDeepLink(inviteCode);
      } else if (workspaceLinkActivation(location) case final activation?) {
        await _openLink(location!, activation);
      }
      if (!_hasExplicitRoot &&
          widget.initialLocation?.path.startsWith('/settings') == true) {
        unawaited(_activate(WorkspaceAppActivation.settings()));
      }
    } catch (error) {
      if (mounted) _update(() => _startupError = error);
    }
  }

  Future<void> _selectBrain(
    String brain, {
    String? show,
    bool reconnect = false,
  }) async {
    if (_brain == brain && !reconnect) return;
    unawaited(_readKnownApps(brain));
    final root = WorkspaceAppState._effectiveRoot;
    if (root.isNotEmpty) {
      final rootName = '$brain/$root';
      final isDesktop =
          WorkspaceAppState._rootKind == 'view' &&
          rootName == '$brain/apps/desktop/view';
      _syncSession(brain, isDesktopRoot: isDesktop);
      _update(() {
        _brain = brain;
        _rootName = rootName;
        _renderKind = WorkspaceAppState._rootKind;
        _hasExplicitRoot = true;
      });
      return;
    }
    final client = widget.programmingClient!;
    final connection = await client.appRequest(brain, 'connect', body: {});
    if (connection['root'] case final Map<Object?, Object?> root) {
      final name = root['name'] as String;
      final kind = root['kind'] as String;
      final shellMode = connection['shellMode'] as String?;
      if (!mounted) return;
      final isDesktop =
          shellMode == 'desktop' ||
          (kind == 'view' && name == '$brain/apps/desktop/view');
      _syncSession(brain, isDesktopRoot: isDesktop);
      _update(() {
        _brain = brain;
        _rootName = isDesktop ? '$brain/apps/desktop/view' : name;
        _activationApp = connection['activationApp'] as String?;
        _renderKind = isDesktop ? 'view' : kind;
        _hasExplicitRoot = !isDesktop;
      });
      return;
    }
    var snap = await client.readWorkspace(brain);
    if (show != null && (snap.path.isEmpty || snap.path.last != show)) {
      snap = await client.showNeuron(
        brain,
        show,
        const Uuid().v4(),
        snap.revision,
      );
    }
    if (!mounted) return;
    _syncSession(brain, isDesktopRoot: true);
    _update(() {
      _brain = brain;
      _rootName = '$brain/apps/desktop/view';
      _activationApp = connection['activationApp'] as String?;
      _renderKind = 'view';
      _hasExplicitRoot = false;
      _workspaceSnapshot = snap;
      _focusedNeuron = snap.path.isNotEmpty
          ? snap.path.last
          : (show ?? '$brain/apps/ino');
    });
  }

  Future<void> _reconnect(ReconnectActivation activation) async {
    final brain = _brain!;
    final app = activation.application;
    final operation = activation.operation;
    if (app != null && operation != null) {
      await widget.programmingClient!.requestApp(
        brain,
        app,
        operation,
        activation.input ?? '',
      );
    }
    if (WorkspaceAppState._effectiveRoot.isEmpty) {
      final before = _rootName;
      for (var attempt = 0; attempt < 10 && mounted; attempt++) {
        await _selectBrain(brain, reconnect: true);
        if (_rootName != before || operation == null) return;
        await Future<void>.delayed(const Duration(milliseconds: 300));
      }
    }
    if (!mounted) return;
    _toast('Layout will change on next start');
  }

  void _toast(String message, {UiTone tone = UiTone.neutral}) {
    final overlay = _navigator.currentState?.overlay?.context;
    if (overlay != null) showKitToast(overlay, message, tone: tone);
  }

  Future<void> _tool(String name) async {
    final client = widget.programmingClient!;
    final navigator = _navigator.currentState!;
    try {
      switch (name) {
        case 'profile':
          final navContext = _navigator.currentContext;
          if (navContext != null) {
            await showPersonalProfileDialog(
              navContext,
              session: _session,
              uiClient: client,
              onOpenFriendsWorkspace: () => unawaited(
                _activate(
                  WorkspaceAppActivation(
                    brainId: _brain,
                    application: 'friends',
                    operation: 'open',
                  ),
                ),
              ),
              onSaveGuestBrain: _isGuestSession ? _triggerSaveGuestBrain : null,
              onProfileUpdated: (_) {
                if (mounted) _update(() {});
                unawaited(_session?.refreshPersonalProfile());
              },
            );
          }
        case 'preferences':
          await _activate(WorkspaceAppActivation.settings());
        case 'api-keys':
          await _activate(
            WorkspaceAppActivation.settings(
              brainId: _brain,
              tab: 'keys',
              section: 'keys',
            ),
          );
        case 'downloads':
          final navContext = _navigator.currentContext;
          if (navContext != null) {
            await showDownloadAppsDialog(
              navContext,
              onOpenUrl: widget.onOpenUrl,
              downloadHubUri: client.baseUri.resolve('/download'),
            );
          }
        case 'compute':
          navigator.push(
            MaterialPageRoute<void>(
              builder: (_) => Scaffold(
                body: ComputeUsagePanel(
                  client: client,
                  workspaceId: _brain!,
                  workspaceName: _brain!,
                  onClose: () => navigator.pop(),
                ),
              ),
            ),
          );
        case 'palette':
          _update(() => _paletteOpen = !_paletteOpen);
        case 'switch':
          await widget.onSwitchAccount?.call();
      }
    } catch (_) {
      if (mounted) {
        _toast('Could not open that tool. Try again.', tone: UiTone.error);
      }
    }
  }

  Future<void> _persistBarLayout(
    BrainSessionController session,
    BarLayout next,
  ) async {
    try {
      await session.callNeuron(
        'IntoChat.OS.Modules.Apps.IUserSettings',
        'settings',
        'SetBarLayout',
        [next.id],
      );
    } catch (error) {
      if (!mounted) return;
      final friendly = FriendlyErrorFormatter.format(
        error,
        action: 'update the bar layout',
      );
      _toast(friendly.summary, tone: UiTone.error);
    }
  }
}
