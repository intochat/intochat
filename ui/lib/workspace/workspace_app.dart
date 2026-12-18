import 'dart:async';

import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:uuid/uuid.dart';

import '../connections/connect_window.dart';
import '../desktop/bar/account_profile_button.dart';
import '../desktop/launcher/command_palette.dart';
import '../desktop/bar/desktop_overlays.dart';
import '../desktop/guest/guest_status_pill.dart';
import '../desktop/shell/live_desktop_shell.dart';
import '../host/host_chat_first_shell.dart';
import '../src/calls/call_api.dart';
import '../src/calls/call_overlay_shell.dart';
import 'app_surface_factory.dart';
import 'apps/app_activations.dart';
import 'secret_vault_sheet.dart';
import 'shell_activation_router.dart';
import 'known_apps.dart';
import 'workspace_store.dart';
import 'workspace_link.dart';
import 'compute_usage_panel.dart';
import 'profile/personal_profile_sheet.dart';
import 'workspace_preferences_io.dart'
    if (dart.library.js_interop) 'workspace_preferences_web.dart'
    as preferences;

export 'shell_activation_router.dart' show settingsActivation;

class WorkspaceApp extends StatefulWidget {
  const WorkspaceApp({
    super.key,
    this.store,
    this.onSwitchAccount,
    this.initialLocation,
    this.persistenceKey = 'intochatos.preferences.v1',
    this.onOpenUrl,
    this.kernelBaseUri,
    this.statusMessage,
    this.programmingClient,
    this.isGuest,
    this.isEphemeral,
    this.guestRemaining,
    this.onSaveGuestBrain,
    this.shellModeOverride,
    this.standaloneWindowApp,
  });
  final WorkspaceStore? store;
  final Future<void> Function()? onSwitchAccount;
  final Uri? initialLocation, kernelBaseUri;
  final String persistenceKey;
  final OpenUrl? onOpenUrl;
  final String? statusMessage;
  final IntoChatOSUiClient? programmingClient;
  final bool? isGuest;
  final bool? isEphemeral;
  final Duration? guestRemaining;
  final VoidCallback? onSaveGuestBrain;
  final ShellMode? shellModeOverride;
  final String? standaloneWindowApp;
  @override
  State<WorkspaceApp> createState() => WorkspaceAppState();
}

class WorkspaceAppState extends State<WorkspaceApp>
    with WidgetsBindingObserver {
  // A connector may mount any app-authored root. Product composition stays in that app.
  static const _root = String.fromEnvironment('INTOCHATOS_ROOT');
  static String get _effectiveRoot {
    final q = Uri.base.queryParameters['root']?.trim() ?? '';
    return q.isNotEmpty ? q : _root;
  }

  static const _rootKind = String.fromEnvironment(
    'INTOCHATOS_ROOT_KIND',
    defaultValue: 'layout',
  );
  late final WorkspaceStore store =
      widget.store ??
      WorkspaceStore(
        readPreferences: () =>
            preferences.readPreferences(widget.persistenceKey),
        writePreferences: (value) =>
            preferences.writePreferences(widget.persistenceKey, value),
      );
  bool get _isGuestSession => resolveIsGuestSession(
    isGuest: widget.isGuest,
    isEphemeral: widget.isEphemeral,
    clientIsGuest: widget.programmingClient?.isGuestSession,
    principalId: widget.programmingClient?.principalId,
    brainId: _brain,
  );

  Duration? get _guestRemaining =>
      widget.guestRemaining ?? widget.programmingClient?.guestRemaining;

  void _triggerSaveGuestBrain() {
    if (widget.onSaveGuestBrain != null) {
      widget.onSaveGuestBrain!();
      return;
    }
    if (widget.onSwitchAccount != null) {
      unawaited(widget.onSwitchAccount!());
    }
  }

  // The apps an OpenWindow intent may open: the launcher's and the brain's installed apps.
  Set<String> _knownApps = knownAppsFor(const []);
  BrainSessionController? _session;

  late final NavigationCoordinator _navigationCoordinator =
      NavigationCoordinator(
        onFocusWindow: (target) async {
          if (_activationRouter.isRecordingNavigation) return;
          await _activationRouter.launchOrFocusApp(
            target,
            recordHistory: false,
          );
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

  late final ShellActivationRouter _activationRouter = ShellActivationRouter(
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
              // Connect preselects its connector; the connection is the one the activation names, else the connector.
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
        setState(() {
          _departureRefusal = null;
          _workspaceSnapshot = snap;
          _focusedNeuron = snap.path.isNotEmpty ? snap.path.last : neuron;
        });
      }
    },
    onSwitchExplicitSurface: (brain, app, neuron) {
      if (!mounted) return;
      setState(() {
        _departureRefusal = null;
        _rootName = '$brain/apps/$app/view';
        _renderKind = 'view';
        _focusedNeuron = neuron;
        _surfaceReloadEpoch++;
      });
    },
    onDepartureRefused: (refusal) {
      if (!mounted) return;
      setState(() {
        _departureRefusal = refusal;
        _surfaceReloadEpoch++;
      });
    },
    onRegisterKnownApp: (normApp) {
      if (!_knownApps.contains(normApp)) {
        final next = {..._knownApps, normApp};
        _session?.updateInstalledApps(next);
        if (mounted) setState(() => _knownApps = next);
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
        onRemoteStylePreset: (selected) {
          if (mounted) {
            setState(() => _presetOverride = selected);
          }
        },
        onRemoteThemeMode: (mode) {
          if (mounted) setState(() => _themeMode = mode);
        },
        onRemoteBarLayout: (layout) {
          if (mounted) setState(() => _barLayout = layout);
        },
        onRemoteDesktopTone: (tone) {
          if (mounted) setState(() => _desktopTone = tone);
        },
        onRemoteBarNotifications: (show) {
          if (mounted) setState(() => _showBarNotifications = show);
        },
        onRemoteBarCompute: (show) {
          if (mounted) setState(() => _showBarCompute = show);
        },
        onRemoteBarClock: (show) {
          if (mounted) setState(() => _showBarClock = show);
        },
        onRemoteAppearanceExtras: (extras) {
          if (!mounted) return;
          final syncedDensity = extras.density;
          if (syncedDensity != null &&
              syncedDensity.isNotEmpty &&
              store.settings.density != UiDensity.fromId(syncedDensity).id) {
            store.settings.density = syncedDensity;
            unawaited(store.save());
          }
          setState(() {
            _remoteAccent = extras.accent;
            _remoteDensity = extras.density;
            _remoteRadius = extras.radius;
            _remoteMotion = extras.motion;
          });
        },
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
        setState(() => _knownApps = next);
      }
    } catch (_) {
      // An installed app opens again after the next read.
    }
  }

  final _navigator = GlobalKey<NavigatorState>();
  String? _rootName;
  String? _activationApp;
  String _renderKind = 'layout';
  bool _hasExplicitRoot = false;
  String? _brain;
  String? _focusedNeuron;
  WorkspaceSnapshot? _workspaceSnapshot;
  Object? _startupError;
  bool _ready = false;
  bool _paletteOpen = false;
  BarLayout _barLayout = BarLayout.floatingGlass;
  ThemeMode? _themeMode;
  IcStylePreset? _presetOverride;
  DesktopTone _desktopTone = DesktopTone.cream;
  bool _showBarNotifications = true;
  bool _showBarCompute = true;
  bool _showBarClock = true;
  String? _remoteAccent;
  String? _remoteDensity;
  String? _remoteRadius;
  String? _remoteMotion;
  Uri? _pendingLocation;
  String? _departureRefusal;
  int _surfaceReloadEpoch = 0;
  UiThemeSeeds _themeSeeds = UiThemeSeeds.warmPaper;
  bool _hasCustomThemeSeeds = false;

  UiThemeSeeds get themeSeeds => _themeSeeds;

  void setThemeSeeds(UiThemeSeeds seeds) {
    if (!mounted) return;
    final densityChanged = store.settings.density != seeds.density.id;
    if (densityChanged) {
      store.settings.density = seeds.density.id;
      unawaited(store.save());
    }
    setState(() {
      _themeSeeds = seeds;
      _hasCustomThemeSeeds = true;
      _remoteDensity = seeds.density.id;
    });
    if (densityChanged) {
      _persistRemoteDensity(seeds.density);
    }
  }

  void setOsDensity(UiDensity density) {
    if (!mounted) return;
    if (store.settings.density != density.id) {
      store.settings.density = density.id;
      unawaited(store.save());
    }
    setState(() {
      _remoteDensity = density.id;
      if (_hasCustomThemeSeeds) {
        _themeSeeds = _themeSeeds.copyWith(density: density);
      }
    });
    _persistRemoteDensity(density);
  }

  void _persistRemoteDensity(UiDensity density) {
    if (_session case final session?) {
      session.preferences.updateOptimistic(
        (current) => current.copyWith(density: density.id),
      );
      unawaited(
        session.patchPreferences({
          'appearance': {'density': density.id},
        }),
      );
    }
  }

  void resetThemeSeeds() {
    if (!mounted) return;
    setState(() {
      _hasCustomThemeSeeds = false;
    });
  }

  String? get currentBrain => _brain;
  WorkspaceSnapshot? get workspaceSnapshot => _workspaceSnapshot;
  String get focusedNeuron =>
      _focusedNeuron ??
      (_workspaceSnapshot != null && _workspaceSnapshot!.path.isNotEmpty
          ? _workspaceSnapshot!.path.last
          : '${_brain ?? ''}/apps/ino');
  Future<void> activateShell(ShellActivation activation) =>
      _activate(activation);
  Future<void> activateAction(Map<String, dynamic> action) =>
      _activateWire(action);
  Future<void> show(String neuron) async {
    final client = widget.programmingClient;
    final brain = _brain;
    if (client == null || brain == null) return;
    final snap = await client.showNeuron(
      brain,
      neuron,
      const Uuid().v4(),
      _workspaceSnapshot?.revision ?? 0,
    );
    if (mounted) {
      setState(() {
        _workspaceSnapshot = snap;
        _focusedNeuron = snap.path.isNotEmpty ? snap.path.last : neuron;
      });
    }
  }

  Future<void> home() async {
    final client = widget.programmingClient;
    final brain = _brain;
    if (client == null || brain == null) return;
    final snap = await client.homeNeuron(
      brain,
      const Uuid().v4(),
      _workspaceSnapshot?.revision ?? 0,
    );
    if (mounted) {
      setState(() {
        _workspaceSnapshot = snap;
        _focusedNeuron = snap.path.isNotEmpty ? snap.path.last : brain;
      });
    }
  }

  @override
  void initState() {
    super.initState();
    _pendingLocation = widget.initialLocation;
    WidgetsBinding.instance.addObserver(this);
    store.addListener(_changed);
    unawaited(_start());
  }

  @override
  void didChangePlatformBrightness() {
    if (mounted && !_hasCustomThemeSeeds) setState(() {});
  }

  @override
  Future<bool> didPushRouteInformation(
    RouteInformation routeInformation,
  ) async {
    if (callInviteCodeFromUri(routeInformation.uri) case final inviteCode?) {
      if (!_ready) {
        _pendingLocation = routeInformation.uri;
      } else {
        _handleCallInviteDeepLink(inviteCode);
      }
      return true;
    }
    final activation = workspaceLinkActivation(routeInformation.uri);
    if (activation == null) return false;
    if (!_ready) {
      _pendingLocation = routeInformation.uri;
    } else {
      await _openLink(routeInformation.uri, activation);
    }
    return true;
  }

  String? _activeGlobalCallRoomId;
  VoidCallback? _closeGlobalCall;

  void _joinIncomingCallNotification(
    OsNotificationItem item, {
    required bool video,
  }) {
    final session = _session;
    final client = widget.programmingClient;
    session?.dismissIncomingCallNotification(item.id);
    final parsed = BrainSessionController.parseIncomingCallActionUrl(
      item.actionUrl,
    );
    if (item.actionUrl != null && item.actionUrl!.trim().isNotEmpty) {
      unawaited(_activate(OpenWindowActivation(uri: item.actionUrl!.trim())));
    }
    if (client == null ||
        parsed.conversationId == null ||
        (_activeGlobalCallRoomId != null &&
            parsed.roomId != null &&
            _activeGlobalCallRoomId == parsed.roomId)) {
      return;
    }
    final overlayContext =
        _navigator.currentState?.overlay?.context ?? _navigator.currentContext;
    if (!mounted || overlayContext == null) return;
    _closeGlobalCall?.call();
    final targetRoomId = parsed.roomId;
    _activeGlobalCallRoomId = targetRoomId;
    _closeGlobalCall = showLiveKitCallOverlay(
      context: overlayContext,
      api: CallApi.fromUiClient(client),
      conversationId: parsed.conversationId!,
      callTitle: item.title.replaceFirst(
        RegExp(
          r'^Incoming\s+(?:video|voice)\s+call\s+from\s+',
          caseSensitive: false,
        ),
        '',
      ),
      includeIno: true,
      initialVideoEnabled: video,
      roomId: targetRoomId,
      hostBrain: parsed.hostBrain,
      displayName:
          session?.profileDisplayName ??
          client.displayName ??
          client.principalId,
      onClosed: () {
        if (_activeGlobalCallRoomId == targetRoomId) {
          _activeGlobalCallRoomId = null;
          _closeGlobalCall = null;
        }
      },
    );
  }

  Future<void> _promptJoinCall() async {
    if (_isGuestSession) {
      _toast(
        'Save your brain to join a call, then join again.',
        tone: UiTone.neutral,
      );
      _triggerSaveGuestBrain();
      return;
    }
    final navigatorContext = _navigator.currentContext;
    if (navigatorContext == null || !mounted) return;
    final input = await showDialog<String>(
      context: navigatorContext,
      builder: (_) => const _JoinCallDialog(),
    );
    if (!mounted || input == null) return;
    if (callInviteCodeFromInput(input) case final code?) {
      _handleCallInvite(code, fromLink: false);
    }
  }

  void _handleCallInviteDeepLink(String inviteCode) =>
      _handleCallInvite(inviteCode, fromLink: true);

  void _handleCallInvite(String inviteCode, {required bool fromLink}) {
    final client = widget.programmingClient;
    if (client == null || !mounted) return;
    // A Day-0 guest cannot redeem an invite: the server refuses an anonymous join. The deep link
    // keeps /join/{code} as the return address; the dialog refuses earlier and keeps no code.
    if (_isGuestSession) {
      _triggerSaveGuestBrain();
      return;
    }
    WidgetsBinding.instance.addPostFrameCallback((_) {
      final overlayContext =
          _navigator.currentState?.overlay?.context ??
          _navigator.currentContext;
      if (!mounted || overlayContext == null) return;
      // One overlay owns the call: a join replaces whatever call was live, so no second
      // controller lingers under the new one.
      _closeGlobalCall?.call();
      _activeGlobalCallRoomId = null;
      _closeGlobalCall = showLiveKitCallOverlay(
        context: overlayContext,
        api: CallApi.fromUiClient(client),
        conversationId: 'main',
        callTitle: 'Shared Call',
        includeIno: true,
        inviteCode: inviteCode,
        displayName: client.displayName ?? client.principalId,
        onClosed: () {
          _activeGlobalCallRoomId = null;
          _closeGlobalCall = null;
        },
      );
      if (fromLink) {
        unawaited(
          SystemNavigator.routeInformationUpdated(
            uri: Uri.parse('/'),
            replace: true,
          ),
        );
      }
    });
  }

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

  void _changed() {
    if (mounted) setState(() {});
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
      if (mounted) setState(() => _startupError = error);
    }
  }

  Future<void> _selectBrain(
    String brain, {
    String? show,
    bool reconnect = false,
  }) async {
    if (_brain == brain && !reconnect) return;
    unawaited(_readKnownApps(brain));
    final root = _effectiveRoot;
    if (root.isNotEmpty) {
      final rootName = '$brain/$root';
      final isDesktop =
          _rootKind == 'view' && rootName == '$brain/apps/desktop/view';
      _syncSession(brain, isDesktopRoot: isDesktop);
      setState(() {
        _brain = brain;
        _rootName = rootName;
        _renderKind = _rootKind;
        _hasExplicitRoot = true;
      });
      return;
    }
    final client = widget.programmingClient!;
    final connection = await client.appRequest(brain, 'connect', body: {});
    if (connection['root'] case final Map root) {
      final name = root['name'] as String;
      final kind = root['kind'] as String;
      final shellMode = connection['shellMode'] as String?;
      if (!mounted) return;
      final isDesktop =
          shellMode == 'desktop' ||
          (kind == 'view' && name == '$brain/apps/desktop/view');
      _syncSession(brain, isDesktopRoot: isDesktop);
      setState(() {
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
    setState(() {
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

  // LiveDesktopShell handles responsive narrow/wide layout natively via LayoutBuilder.

  // The request is handled asynchronously, so connect again (a few times, briefly) until the root changes.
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
    // A fixed root (INTOCHATOS_ROOT or ?root=...) never changes on connect: say so at once.
    if (_effectiveRoot.isEmpty) {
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

  Future<void> _activate(ShellActivation activation) async {
    if (widget.programmingClient == null) return;
    await _activationRouter.activate(activation);
  }

  Future<void> _activateWire(Map<String, dynamic> action) async {
    if (widget.programmingClient == null) return;
    await _activationRouter.activateWire(action);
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
                if (mounted) setState(() {});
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
          setState(() => _paletteOpen = !_paletteOpen);
        case 'switch':
          await widget.onSwitchAccount?.call();
      }
    } catch (_) {
      if (mounted) {
        _toast('Could not open that tool. Try again.', tone: UiTone.error);
      }
    }
  }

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
    var next = seeds;
    final accent = uiAccentColor(_remoteAccent);
    if (accent != null) next = next.copyWith(accent: accent);
    if (_remoteDensity != null) {
      next = next.copyWith(
        density: uiEnumOr(UiDensity.values, _remoteDensity, next.density),
      );
    }
    if (_remoteRadius != null) {
      next = next.copyWith(
        radiusScale: uiEnumOr(
          UiRadiusScale.values,
          _remoteRadius,
          next.radiusScale,
        ),
      );
    }
    if (_remoteMotion != null) {
      next = next.copyWith(
        motion: uiEnumOr(UiMotionMode.values, _remoteMotion, next.motion),
      );
    }
    return next;
  }

  bool get _isDesktopRoot =>
      _brain != null &&
      _renderKind == 'view' &&
      _rootName == '$_brain/apps/desktop/view';

  String get _effectiveTheme => store.settings.theme;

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

  @override
  void dispose() {
    WidgetsBinding.instance.removeObserver(this);
    _navigationCoordinator.dispose();
    _session?.dispose();
    store.removeListener(_changed);
    if (widget.store == null) store.dispose();
    super.dispose();
  }

  UiThemeSeeds? _cachedSeeds;
  ThemeData? _cachedThemeData;

  ThemeData _themeDataFor(UiThemeSeeds seeds) {
    if (_cachedSeeds == seeds && _cachedThemeData != null) {
      return _cachedThemeData!;
    }
    _cachedSeeds = seeds;
    return _cachedThemeData = seeds.toThemeData();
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
        onTogglePalette: () => setState(() => _paletteOpen = !_paletteOpen),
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
      onTogglePalette: () => setState(() => _paletteOpen = !_paletteOpen),
      onCycleBarLayout: () {
        final next =
            BarLayout.values[(_barLayout.index + 1) % BarLayout.values.length];
        setState(() => _barLayout = next);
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

  @override
  Widget build(BuildContext context) {
    final activeSeeds = _resolveActiveSeeds(context);
    final themeData = _themeDataFor(activeSeeds);
    return MaterialApp(
      navigatorKey: _navigator,
      debugShowCheckedModeBanner: false,
      theme: themeData,
      darkTheme: themeData,
      themeMode: activeSeeds.brightness == Brightness.dark
          ? ThemeMode.dark
          : ThemeMode.light,
      builder: (context, child) {
        return UiThemeSeedsController(
          seeds: activeSeeds,
          setSeeds: setThemeSeeds,
          resetSeeds: resetThemeSeeds,
          child: UiSeedThemeScope(
            seeds: activeSeeds,
            wrapTheme: false,
            child: MediaQuery(
              data: MediaQuery.of(context).copyWith(
                disableAnimations:
                    store.settings.reducedMotion ||
                    MediaQuery.disableAnimationsOf(context),
              ),
              child: child!,
            ),
          ),
        );
      },
      home: Shortcuts(
        shortcuts: kNavigationShortcuts,
        child: Actions(
          actions: <Type, Action<Intent>>{
            CommandPaletteIntent: CallbackAction<CommandPaletteIntent>(
              onInvoke: (_) {
                setState(() => _paletteOpen = !_paletteOpen);
                return null;
              },
            ),
            NavigationBackIntent: CallbackAction<NavigationBackIntent>(
              onInvoke: (_) {
                if (_navigationCoordinator.canGoBack) {
                  unawaited(_navigationCoordinator.navigateBack());
                }
                return null;
              },
            ),
            NavigationForwardIntent: CallbackAction<NavigationForwardIntent>(
              onInvoke: (_) {
                if (_navigationCoordinator.canGoForward) {
                  unawaited(_navigationCoordinator.navigateForward());
                }
                return null;
              },
            ),
            DismissOverlayIntent: CallbackAction<DismissOverlayIntent>(
              onInvoke: (_) {
                if (_paletteOpen) {
                  setState(() => _paletteOpen = false);
                }
                return null;
              },
            ),
          },
          child: Scaffold(
            body: Stack(
              fit: StackFit.expand,
              children: [
                _rootName != null && _brain != null && _session != null
                    ? BrainSessionScope(
                        controller: _session!,
                        child: SafeArea(child: _buildActiveShellSurface()),
                      )
                    : Center(
                        child: ConstrainedBox(
                          constraints: const BoxConstraints(maxWidth: 440),
                          child: Padding(
                            padding: const EdgeInsets.all(24),
                            child: Column(
                              mainAxisSize: MainAxisSize.min,
                              children: [
                                Text(
                                  _startupError?.toString() ??
                                      widget.statusMessage ??
                                      'Connect to your brain to begin.',
                                  textAlign: TextAlign.center,
                                ),
                                if (_startupError != null) ...[
                                  const SizedBox(height: 16),
                                  Wrap(
                                    spacing: 12,
                                    runSpacing: 8,
                                    alignment: WrapAlignment.center,
                                    children: [
                                      FilledButton(
                                        key: const ValueKey(
                                          'workspace-startup-retry',
                                        ),
                                        onPressed: () {
                                          setState(() => _startupError = null);
                                          unawaited(_start());
                                        },
                                        child: const Text('Retry'),
                                      ),
                                      if (widget.onSwitchAccount != null)
                                        OutlinedButton(
                                          key: const ValueKey(
                                            'workspace-startup-switch-account',
                                          ),
                                          onPressed: () => unawaited(
                                            widget.onSwitchAccount!(),
                                          ),
                                          child: const Text('Sign out'),
                                        ),
                                    ],
                                  ),
                                ],
                              ],
                            ),
                          ),
                        ),
                      ),
                if (_session case final BrainSessionController activeSession)
                  ListenableBuilder(
                    listenable: activeSession,
                    builder: (context, _) {
                      final incoming =
                          activeSession.activeIncomingCallNotification;
                      if (incoming == null) return const SizedBox.shrink();
                      final parsed =
                          BrainSessionController.parseIncomingCallActionUrl(
                            incoming.actionUrl,
                          );
                      final c = UiColors.of(context);
                      return Positioned(
                        top: 12,
                        left: 16,
                        right: 16,
                        child: SafeArea(
                          child: Center(
                            child: ConstrainedBox(
                              constraints: const BoxConstraints(maxWidth: 560),
                              child: Material(
                                key: const ValueKey(
                                  'workspace-incoming-call-banner',
                                ),
                                elevation: 10,
                                borderRadius: BorderRadius.circular(14),
                                color: c.surfaceElevated,
                                child: Container(
                                  padding: const EdgeInsets.symmetric(
                                    horizontal: 14,
                                    vertical: 10,
                                  ),
                                  decoration: BoxDecoration(
                                    borderRadius: BorderRadius.circular(14),
                                    border: Border.all(
                                      color: c.done.withValues(alpha: 0.55),
                                    ),
                                  ),
                                  child: Row(
                                    children: [
                                      Container(
                                        width: 34,
                                        height: 34,
                                        decoration: BoxDecoration(
                                          color: c.done.withValues(alpha: 0.16),
                                          shape: BoxShape.circle,
                                        ),
                                        child: Icon(
                                          parsed.video
                                              ? Icons.videocam_rounded
                                              : Icons.phone_in_talk_rounded,
                                          size: 18,
                                          color: c.done,
                                        ),
                                      ),
                                      const SizedBox(width: 12),
                                      Expanded(
                                        child: Column(
                                          mainAxisSize: MainAxisSize.min,
                                          crossAxisAlignment:
                                              CrossAxisAlignment.start,
                                          children: [
                                            Text(
                                              incoming.title,
                                              maxLines: 1,
                                              overflow: TextOverflow.ellipsis,
                                              style: UiType.textStyle(
                                                13,
                                                weight: FontWeight.w600,
                                                color: c.textStrong,
                                              ),
                                            ),
                                            if (incoming.body.isNotEmpty)
                                              Text(
                                                incoming.body,
                                                maxLines: 1,
                                                overflow: TextOverflow.ellipsis,
                                                style: UiType.textStyle(
                                                  12,
                                                  color: c.textMuted,
                                                ),
                                              ),
                                          ],
                                        ),
                                      ),
                                      const SizedBox(width: 8),
                                      FilledButton.icon(
                                        key: const ValueKey(
                                          'workspace-incoming-call-join',
                                        ),
                                        style: FilledButton.styleFrom(
                                          backgroundColor: c.done,
                                          foregroundColor: c.onAccent,
                                          visualDensity: VisualDensity.compact,
                                        ),
                                        onPressed: () =>
                                            _joinIncomingCallNotification(
                                              incoming,
                                              video: parsed.video,
                                            ),
                                        icon: Icon(
                                          parsed.video
                                              ? Icons.videocam_rounded
                                              : Icons.call_rounded,
                                          size: 16,
                                        ),
                                        label: const Text('Join'),
                                      ),
                                      const SizedBox(width: 4),
                                      IconButton(
                                        key: const ValueKey(
                                          'workspace-incoming-call-dismiss',
                                        ),
                                        tooltip: 'Dismiss',
                                        visualDensity: VisualDensity.compact,
                                        icon: Icon(
                                          Icons.close,
                                          size: 18,
                                          color: c.textMuted,
                                        ),
                                        onPressed: () => activeSession
                                            .dismissIncomingCallNotification(
                                              incoming.id,
                                            ),
                                      ),
                                    ],
                                  ),
                                ),
                              ),
                            ),
                          ),
                        ),
                      );
                    },
                  ),
                if (_departureRefusal case final String refusalMessage)
                  Positioned(
                    top: 12,
                    left: 16,
                    right: 16,
                    child: SafeArea(
                      child: Center(
                        child: ConstrainedBox(
                          constraints: const BoxConstraints(maxWidth: 640),
                          child: Builder(
                            builder: (context) {
                              final c = UiColors.of(context);
                              final tokens = UiTokens.of(context);
                              return Material(
                                key: const ValueKey(
                                  'workspace-departure-refusal-banner',
                                ),
                                elevation: 0,
                                borderRadius: BorderRadius.circular(
                                  tokens.card,
                                ),
                                color: c.errorBg,
                                child: Container(
                                  decoration: BoxDecoration(
                                    borderRadius: BorderRadius.circular(
                                      tokens.card,
                                    ),
                                    border: Border.all(
                                      color: c.error.withValues(alpha: 0.35),
                                    ),
                                    boxShadow: UiShadows.md(c),
                                  ),
                                  padding: const EdgeInsets.symmetric(
                                    horizontal: 14,
                                    vertical: 10,
                                  ),
                                  child: Row(
                                    children: [
                                      Icon(
                                        LucideIcons.triangleAlert,
                                        size: 16,
                                        color: c.error,
                                      ),
                                      const SizedBox(width: 10),
                                      Expanded(
                                        child: Text(
                                          refusalMessage,
                                          style: UiType.textStyle(
                                            13,
                                            weight: FontWeight.w500,
                                            color: c.textStrong,
                                          ),
                                        ),
                                      ),
                                      IconButton(
                                        key: const ValueKey(
                                          'workspace-departure-refusal-dismiss',
                                        ),
                                        tooltip: 'Dismiss',
                                        icon: Icon(
                                          LucideIcons.x,
                                          size: 16,
                                          color: c.textMuted,
                                        ),
                                        onPressed: () => setState(
                                          () => _departureRefusal = null,
                                        ),
                                      ),
                                    ],
                                  ),
                                ),
                              );
                            },
                          ),
                        ),
                      ),
                    ),
                  ),
                if (_paletteOpen)
                  CommandPalette(
                    apps: _session?.launcherApps ?? const [],
                    onClose: () => setState(() => _paletteOpen = false),
                    onJoinCall: () => unawaited(_promptJoinCall()),
                    onLaunchApp: (appId) {
                      if (appId == 'settings') {
                        unawaited(_activate(WorkspaceAppActivation.settings()));
                      } else {
                        unawaited(
                          _activate(
                            WorkspaceAppActivation(
                              application: appId,
                              operation: 'open',
                            ),
                          ),
                        );
                      }
                    },
                    onAskIno: (prompt) => unawaited(
                      _activate(
                        WorkspaceAppActivation(
                          application: 'ino',
                          operation: 'send',
                          input: prompt,
                        ),
                      ),
                    ),
                    onCycleBarLayout: () {
                      final next =
                          BarLayout.values[(_barLayout.index + 1) %
                              BarLayout.values.length];
                      setState(() => _barLayout = next);
                      if (_session case final session?) {
                        unawaited(_persistBarLayout(session, next));
                      }
                    },
                    activeDensity: activeSeeds.density,
                    onSelectDensity: setOsDensity,
                  ),
                Positioned.fill(
                  child: DesktopChromeOverlayHost(
                    guestChrome: DesktopGuestChromeConfig(
                      showPill:
                          _isGuestSession &&
                          !_isDesktopRoot &&
                          widget.programmingClient?.chromeless != true,
                      remaining: _guestRemaining,
                      onSaveBrain: _triggerSaveGuestBrain,
                      useSafeArea: true,
                    ),
                  ),
                ),
              ],
            ),
          ),
        ),
      ),
    );
  }
}

/// Paste a call link or an invite code and join the room it names.
class _JoinCallDialog extends StatefulWidget {
  const _JoinCallDialog();

  @override
  State<_JoinCallDialog> createState() => _JoinCallDialogState();
}

class _JoinCallDialogState extends State<_JoinCallDialog> {
  final _controller = TextEditingController();
  String? _error;

  @override
  void dispose() {
    _controller.dispose();
    super.dispose();
  }

  void _submit() {
    final input = _controller.text.trim();
    if (callInviteCodeFromInput(input) == null) {
      setState(() => _error = 'That is not a call link or an invite code.');
      return;
    }
    Navigator.of(context).pop(input);
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return AlertDialog(
      key: const ValueKey('join-call-dialog'),
      backgroundColor: c.surfaceElevated,
      title: const Text('Join a call'),
      content: SizedBox(
        width: 420,
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Text(
              'Paste the link a friend shared, or the invite code.',
              style: UiType.textStyle(13, color: c.textMuted),
            ),
            const SizedBox(height: 12),
            TextField(
              key: const ValueKey('join-call-input'),
              controller: _controller,
              autofocus: true,
              onChanged: (_) {
                if (_error != null) setState(() => _error = null);
              },
              onSubmitted: (_) => _submit(),
              decoration: InputDecoration(
                hintText: 'https://…/join/… or invite code',
                errorText: _error,
              ),
            ),
          ],
        ),
      ),
      actions: [
        TextButton(
          key: const ValueKey('join-call-cancel'),
          onPressed: () => Navigator.of(context).pop(),
          child: const Text('Cancel'),
        ),
        FilledButton(
          key: const ValueKey('join-call-submit'),
          onPressed: _submit,
          child: const Text('Join'),
        ),
      ],
    );
  }
}
