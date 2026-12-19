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

part 'workspace_app_router.dart';
part 'workspace_app_session.dart';
part 'workspace_app_calls.dart';
part 'workspace_app_theme.dart';
part 'workspace_app_overlays.dart';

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

  void _update(VoidCallback fn) => setState(fn);

  Set<String> _knownApps = knownAppsFor(const []);
  BrainSessionController? _session;
  late final NavigationCoordinator _navigationCoordinator =
      _createNavigationCoordinator();
  late final ShellActivationRouter _activationRouter =
      _createActivationRouter();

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
  final DesktopTone _desktopTone = DesktopTone.cream;
  final bool _showBarNotifications = true;
  final bool _showBarCompute = true;
  final bool _showBarClock = true;
  Uri? _pendingLocation;
  String? _departureRefusal;
  int _surfaceReloadEpoch = 0;
  UiThemeSeeds _themeSeeds = UiThemeSeeds.warmPaper;
  bool _hasCustomThemeSeeds = false;
  String? _activeGlobalCallRoomId;
  VoidCallback? _closeGlobalCall;
  UiThemeSeeds? _cachedSeeds;
  ThemeData? _cachedThemeData;

  UiThemeSeeds get themeSeeds => _themeSeeds;

  void setThemeSeeds(UiThemeSeeds seeds) {
    if (!mounted) return;
    if (store.settings.density != seeds.density.id) {
      store.settings.density = seeds.density.id;
      unawaited(store.save());
    }
    setState(() {
      _themeSeeds = seeds;
      _hasCustomThemeSeeds = true;
    });
  }

  void setOsDensity(UiDensity density) {
    if (!mounted) return;
    if (store.settings.density != density.id) {
      store.settings.density = density.id;
      unawaited(store.save());
    }
    setState(() {
      if (_hasCustomThemeSeeds) {
        _themeSeeds = _themeSeeds.copyWith(density: density);
      }
    });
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

  bool get _isDesktopRoot =>
      _brain != null &&
      _renderKind == 'view' &&
      _rootName == '$_brain/apps/desktop/view';

  String get _effectiveTheme => store.settings.theme;

  void _changed() {
    if (mounted) setState(() {});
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

  @override
  void dispose() {
    WidgetsBinding.instance.removeObserver(this);
    _navigationCoordinator.dispose();
    _session?.dispose();
    store.removeListener(_changed);
    if (widget.store == null) store.dispose();
    super.dispose();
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
      home: _buildHomeShell(activeSeeds),
    );
  }
}
