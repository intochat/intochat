import 'dart:async';
import 'dart:convert';

import 'package:flutter/material.dart' show ThemeMode;
import 'package:flutter/widgets.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';

import '../brain_viz/brain_viz_models.dart';
import '../brain_viz/grpc_brain_telemetry_data_source.dart';
import '../core/neuron_method_caller.dart';
import '../design/app_tile.dart' show IcAppIcon;
import '../design/smart_app_tile_spec.dart';
import '../nodes/node_context.dart';
import '../theme/ui_tokens.dart'
    show BarLayout, DesktopTone, IcStylePreset, IcThemeModeAppearance;
import 'folded_apps.dart';
import 'shell_activation.dart';

/// Allowed shell-originated `(scope, operation)` requests for `requestApp`.
/// `window` stands for any open window's app (sandbox controls).
const _desktopShellOperations = <(String, String)>{
  ('desktop', 'open'),
  ('desktop', 'close-app'),
  ('desktop', 'widget-open'),
  ('desktop', 'widget-close'),
  ('settings', 'navigate'),
  ('window', 'sandbox-restart'),
  ('window', 'switch-mode'),
};

bool desktopShellOperationAllowed(String scope, String operation) =>
    _desktopShellOperations.contains((scope, operation));

typedef DesktopProjectionLoader = Future<DesktopShellProjection> Function(
  String brainId,
);

typedef ContractReader = Future<Map<String, dynamic>?> Function(
  String contract,
  String key,
  String method,
);

typedef AppRequester = Future<void> Function(
  String app,
  String operation,
  String input,
);

typedef JournalTailWatcher = Stream<List<JournalTailSignal>> Function(
  String brainId,
  int since,
);

/// Unified brain-scoped session controller encapsulating [IntoChatOSUiClient],
/// [NeuronWatchMux], typed [DesktopShellProjection] reads/watches, and
/// deterministic subscription lifecycles for desktop state, user settings,
/// Ino presence, and notifications with full teardown on brain switch.
class BrainSessionController extends ChangeNotifier {
  BrainSessionController({
    required this._brainId,
    this._client,
    DesktopProjectionLoader? loadProjection,
    NeuronLoader? loadNode,
    Stream<void> Function(String kind, String name)? watchNode,
    NeuronSignalWatcher? watchSignal,
    NeuronMethodCaller? callNeuron,
    ContractReader? readContract,
    NeuronAction? onAction,
    ValueChanged<ShellActivation>? onActivate,
    AppRequester? requestApp,
    JournalTailWatcher? journal,
    bool Function(String app)? knowsApp,
    Iterable<String> installedApps = const [],
    VoiceTranscriber? transcribe,
    VoiceTalker? talk,
    VoiceSpeaker? speak,
    SecretStore? storeSecret,
    ValueChanged<IcStylePreset>? onRemoteStylePreset,
    ValueChanged<ThemeMode>? onRemoteThemeMode,
    ValueChanged<BarLayout>? onRemoteBarLayout,
    ValueChanged<DesktopTone>? onRemoteDesktopTone,
    ValueChanged<bool>? onRemoteBarNotifications,
    ValueChanged<bool>? onRemoteBarCompute,
    ValueChanged<bool>? onRemoteBarClock,
    ValueChanged<
      ({String? accent, String? density, String? radius, String? motion})
    >?
    onRemoteAppearanceExtras,
    void Function(Object error)? onDesktopActionError,
    BrainTelemetryDataSource? brainTelemetry,
    this.reconnectDelay = const Duration(seconds: 2),
    bool desktopEnabled = false,
  }) : _loadProjectionOverride = loadProjection,
       _loadNodeOverride = loadNode,
       _watchNodeOverride = watchNode,
       _watchSignalOverride = watchSignal,
       _callNeuronOverride = callNeuron,
       _readContractOverride = readContract,
       _onActionOverride = onAction,
       _onActivateCallback = onActivate,
       _requestAppOverride = requestApp,
       _journalOverride = journal,
       _knowsAppOverride = knowsApp,
       _installedApps = {for (final a in installedApps) a.toLowerCase()},
       _transcribeOverride = transcribe,
       _talkOverride = talk,
       _speakOverride = speak,
       _storeSecretOverride = storeSecret,
       _onRemoteStylePresetCallback = onRemoteStylePreset,
       _onRemoteThemeModeCallback = onRemoteThemeMode,
       _onRemoteBarLayoutCallback = onRemoteBarLayout,
       _onRemoteDesktopToneCallback = onRemoteDesktopTone,
       _onRemoteBarNotificationsCallback = onRemoteBarNotifications,
       _onRemoteBarComputeCallback = onRemoteBarCompute,
       _onRemoteBarClockCallback = onRemoteBarClock,
       _onRemoteAppearanceExtrasCallback = onRemoteAppearanceExtras,
       _onDesktopActionErrorCallback = onDesktopActionError,
       _brainTelemetryOverride = brainTelemetry {
    if (desktopEnabled) {
      enableDesktopSession(true);
    }
  }

  static const _settingsContract = 'IntoChat.OS.Modules.Apps.IUserSettings';
  static const _appearanceContract =
      'IntoChat.OS.Modules.Apps.IAppearanceSettings';
  static const _appearanceKey = 'appearance';
  static const _profileContract = 'os.profile';
  static const _presenceContract = 'IntoChat.OS.Modules.Apps.IPresence';
  static const _approvalsContract =
      'IntoChat.OS.Modules.Apps.Approvals.IApprovals';
  static const _notificationsContract =
      'IntoChat.OS.Modules.Notifications.INotificationsInbox';
  static const _debuggerContract =
      'IntoChat.OS.Modules.Apps.Debugger.IDebuggerReads';

  final IntoChatOSUiClient? _client;
  final DesktopProjectionLoader? _loadProjectionOverride;
  final NeuronLoader? _loadNodeOverride;
  final Stream<void> Function(String kind, String name)? _watchNodeOverride;
  final NeuronSignalWatcher? _watchSignalOverride;
  final NeuronMethodCaller? _callNeuronOverride;
  final ContractReader? _readContractOverride;
  final NeuronAction? _onActionOverride;
  final ValueChanged<ShellActivation>? _onActivateCallback;
  final AppRequester? _requestAppOverride;
  final JournalTailWatcher? _journalOverride;
  final bool Function(String app)? _knowsAppOverride;
  final VoiceTranscriber? _transcribeOverride;
  final VoiceTalker? _talkOverride;
  final VoiceSpeaker? _speakOverride;
  final SecretStore? _storeSecretOverride;
  final ValueChanged<IcStylePreset>? _onRemoteStylePresetCallback;
  final ValueChanged<ThemeMode>? _onRemoteThemeModeCallback;
  final ValueChanged<BarLayout>? _onRemoteBarLayoutCallback;
  final ValueChanged<DesktopTone>? _onRemoteDesktopToneCallback;
  final ValueChanged<bool>? _onRemoteBarNotificationsCallback;
  final ValueChanged<bool>? _onRemoteBarComputeCallback;
  final ValueChanged<bool>? _onRemoteBarClockCallback;
  final ValueChanged<
    ({String? accent, String? density, String? radius, String? motion})
  >?
  _onRemoteAppearanceExtrasCallback;
  final void Function(Object error)? _onDesktopActionErrorCallback;
  final BrainTelemetryDataSource? _brainTelemetryOverride;

  final Duration reconnectDelay;

  String _brainId;
  int _epoch = 0;
  bool _disposed = false;
  bool _desktopEnabled = false;
  Set<String> _installedApps;
  BrainTelemetryDataSource? _brainTelemetry;
  String? _brainTelemetryBrainId;

  DesktopShellProjection? _projection;
  Object? _desktopError;
  bool _desktopLoading = false;
  bool _desktopReloadAgain = false;

  bool _catalogDirty = true;
  List<SmartAppTileSpec> _launcherApps = const [];
  List<SmartAppTileSpec> _dockApps = const [];
  Map<String, SmartAppTileSpec> _catalogById = const {};

  bool _smart = false;
  PresenceState? _presenceState;
  String? _syncedStylePreset;
  final StreamController<Presence> _presenceController =
      StreamController<Presence>.broadcast();

  List<OsNotificationItem> _notifications = const [];
  int _unreadNotifications = 0;
  bool _notificationsLoaded = false;
  bool _notificationsLoading = false;
  final Set<String> _dismissedCallNotifications = <String>{};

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

  static ({
    String? conversationId,
    String? hostBrain,
    String? roomId,
    bool video,
  })
  parseIncomingCallActionUrl(String? actionUrl) {
    if (actionUrl == null || actionUrl.trim().isEmpty) {
      return (
        conversationId: null,
        hostBrain: null,
        roomId: null,
        video: false,
      );
    }
    final uri = Uri.tryParse(actionUrl.trim());
    final rawArgs = uri?.queryParameters['args'];
    if (rawArgs == null || rawArgs.isEmpty) {
      return (
        conversationId: null,
        hostBrain: null,
        roomId: null,
        video: false,
      );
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
      return (
        conversationId: null,
        hostBrain: null,
        roomId: null,
        video: false,
      );
    }
  }

  ComputeSummary? _computeSummary;
  bool _computeLoaded = false;
  bool _computeLoading = false;

  StreamSubscription<void>? _desktopSub;
  Timer? _desktopReopen;
  StreamSubscription<void>? _settingsSub;
  StreamSubscription<void>? _presenceSub;
  Timer? _presenceReopen;
  StreamSubscription<Map<String, dynamic>>? _notificationsSub;
  StreamSubscription<Map<String, dynamic>>? _profileSub;
  String? _profileDisplayName;
  String? _profileAvatarUrl;
  String? _profileHandle;
  String? _syncedThemeMode;
  String? _syncedBarLayout;
  String? _syncedDesktopTone;
  bool? _syncedBarNotifications;
  bool? _syncedBarCompute;
  bool? _syncedBarClock;
  String? _syncedAccent;
  String? _syncedDensity;
  String? _syncedRadius;
  String? _syncedMotion;

  String? get profileDisplayName => _profileDisplayName;
  String? get profileAvatarUrl => _profileAvatarUrl;
  String? get profileHandle => _profileHandle;

  String get brainId => _brainId;
  IntoChatOSUiClient? get client => _client;
  DesktopShellProjection? get projection => _projection;
  Object? get desktopError => _desktopError;
  bool get smart => _smart;
  PresenceState? get presenceState => _presenceState;
  Stream<Presence> get presenceStream => _presenceController.stream;
  List<OsNotificationItem> get notifications => _notifications;
  int get unreadNotifications => _unreadNotifications;
  bool get notificationsLoaded => _notificationsLoaded;
  bool get notificationsLoading => _notificationsLoading;
  ComputeSummary? get computeSummary => _computeSummary;
  bool get computeLoaded => _computeLoaded;
  bool get computeLoading => _computeLoading;
  Set<String> get installedApps => Set.unmodifiable(_installedApps);

  /// Memoized catalog of all launchable apps (projection tiles, open windows,
  /// pins, and installed apps) recomputed only when projection, installed apps,
  /// or brain changes.
  List<SmartAppTileSpec> get launcherApps {
    _ensureCatalog();
    return _launcherApps;
  }

  /// Memoized ordered dock apps derived from [launcherApps], pins, units, and
  /// open windows.
  List<SmartAppTileSpec> get dockApps {
    _ensureCatalog();
    return _dockApps;
  }

  /// Memoized lowercase-ID lookup table for [launcherApps].
  Map<String, SmartAppTileSpec> get catalogById {
    _ensureCatalog();
    return _catalogById;
  }

  /// Resolves the display title for [appId] from the memoized catalog.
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

  VoiceTranscriber? get transcribe =>
      _transcribeOverride ?? _client?.transcribe;
  VoiceTalker? get talk => _talkOverride ?? _client?.talk;
  VoiceSpeaker? get speak => _speakOverride ?? _client?.speak;
  AttachmentFetcher? get fetchAttachment => _client?.fetchAttachmentBytes;
  AttachmentUploader? get uploadAttachment => _client?.uploadAttachment;
  SecretStore? get storeSecret =>
      _storeSecretOverride ?? _client?.storeSecretReference;

  bool get hasNodeWatch =>
      _watchNodeOverride != null || (_client != null && _client.grpcLive);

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

  /// Switches the active brain, deterministically tearing down ALL subscriptions
  /// and timers (desktop, settings, presence, notifications) before re-subscribing.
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

  // ── Unified Transport & Capability Facade ────────────────────────────────

  Future<UiNodePayload> loadNode(String kind, String name) {
    if (_loadNodeOverride != null) return _loadNodeOverride(kind, name);
    final client = _client;
    if (client == null) {
      return Future.error(StateError('No UI client configured for loadNode.'));
    }
    return client.readNode(_brainId, kind, name);
  }

  Stream<void> watchNode(String kind, String name) {
    if (_watchNodeOverride != null) return _watchNodeOverride(kind, name);
    final client = _client;
    if (client == null || !client.grpcLive) return const Stream.empty();
    return client.watchNode(_brainId, kind, name).map((_) {});
  }

  static (String targetBrain, String scopedKey) _resolveBrainScopedTarget(
    String defaultBrainId,
    String rawKey,
  ) {
    final clean = rawKey.trim();
    if (clean.startsWith('$defaultBrainId/')) {
      return (defaultBrainId, clean);
    }
    final firstSlash = clean.indexOf('/');
    if (firstSlash > 0) {
      final rest = clean.substring(firstSlash + 1);
      // Full NeuronId: `{hostBrain}/conversation/conversations/{room}` or `{hostBrain}/social.posts/default`.
      if (rest.startsWith('conversation/conversations/')) {
        final hostBrain = clean.substring(0, firstSlash);
        final innerKey = rest.substring('conversation/'.length);
        return (hostBrain, '$hostBrain/$innerKey');
      }
      if (rest.startsWith('social.posts/')) {
        final hostBrain = clean.substring(0, firstSlash);
        final innerKey = rest.substring('social.posts/'.length);
        return (hostBrain, '$hostBrain/$innerKey');
      }
    }
    return (defaultBrainId, '$defaultBrainId/$clean');
  }

  Stream<Map<String, dynamic>> watchSignal(
    String contract,
    String key,
    String signal,
  ) {
    if (_watchSignalOverride != null) {
      return _watchSignalOverride(contract, key, signal);
    }
    final client = _client;
    if (client == null || !client.grpcLive) return const Stream.empty();
    final (targetBrain, scopedKey) = _resolveBrainScopedTarget(_brainId, key);
    if (targetBrain != _brainId) {
      // Foreign brains reject gRPC Watch with PermissionDenied; cross-brain DM/Room
      // updates arrive via own-brain ThreadRevisionChanged -> ChatShelfChanged.
      return const Stream.empty();
    }
    return client
        .watches(targetBrain)
        .watch(WatchSourceSpec(contract, scopedKey, [signal]))
        .map((s) => s.payload);
  }

  Future<Map<String, dynamic>?> callNeuron(
    String contract,
    String key,
    String method,
    List<Object?> args,
  ) {
    if (_callNeuronOverride != null) {
      return _callNeuronOverride(contract, key, method, args);
    }
    final client = _client;
    if (client == null) return Future.value(null);
    final (targetBrain, scopedKey) = _resolveBrainScopedTarget(_brainId, key);
    return client.channel.call(targetBrain, contract, scopedKey, method, args);
  }

  Future<Map<String, dynamic>?> readContract(
    String contract,
    String key,
    String method,
  ) {
    if (_readContractOverride != null) {
      return _readContractOverride(contract, key, method);
    }
    final client = _client;
    if (client == null) return Future.value(null);
    final scopedKey = key.startsWith('$_brainId/') ? key : '$_brainId/$key';
    return client.channel.call(_brainId, contract, scopedKey, method, const []);
  }

  /// Applies the typed brain appearance aggregate through
  /// `IAppearanceSettings`, the one writer for style preset and theme mode.
  ///
  /// The current aggregate is read first and only the requested fields are
  /// changed, so tone, language, time zone, date format, accent, density,
  /// radius and motion survive a preset or mode selection.
  Future<void> applyAppearance({ThemeMode? mode, IcStylePreset? preset}) async {
    if (mode == null && preset == null) return;
    final raw = await readContract(_appearanceContract, _appearanceKey, 'Read');
    final current = _appearanceJson(raw);
    if (current == null) {
      throw StateError('Appearance settings are unavailable.');
    }
    if (mode != null) current['mode'] = mode.appearanceWireValue;
    if (preset != null) current['preset'] = preset.wireValue;
    await callNeuron(_appearanceContract, _appearanceKey, 'Apply', [current]);
  }

  static Map<String, dynamic>? _appearanceJson(Map<String, dynamic>? raw) {
    if (raw == null) return null;
    final value = raw['value'];
    if (value is Map) {
      return value.map((key, value) => MapEntry('$key', value));
    }
    return Map<String, dynamic>.from(raw);
  }

  Future<Object?> sendAction(UiAction action) {
    if (_onActionOverride != null) return _onActionOverride(action);
    final client = _client;
    if (client == null) return Future.value(null);
    return client.uiEvent(_brainId, action);
  }

  Future<void> requestApp(String app, String operation, String input) async {
    if (_requestAppOverride != null) {
      await _requestAppOverride(app, operation, input);
      return;
    }
    final client = _client;
    if (client == null) return;
    await client.requestApp(_brainId, app, operation, input);
  }

  void activate(ShellActivation activation) =>
      _onActivateCallback?.call(activation);

  /// Brain-wide live telemetry & inspection data source for `WholeBrainScene`.
  BrainTelemetryDataSource? get brainTelemetry {
    if (_brainTelemetryOverride != null) return _brainTelemetryOverride;
    if (_client == null &&
        _readContractOverride == null &&
        _journalOverride == null) {
      return null;
    }
    final activeBrain = _brainId.isEmpty ? 'local' : _brainId;
    if (_brainTelemetry == null || _brainTelemetryBrainId != activeBrain) {
      _brainTelemetryBrainId = activeBrain;
      _brainTelemetry = GrpcBrainTelemetryDataSource(
        brainId: activeBrain,
        client: _client,
        readContract: readContract,
        watchJournal:
            _journalOverride ??
            (_client == null
                ? null
                : (String b, int since) =>
                      _client.watchJournal(b, since: since)),
      );
    }
    return _brainTelemetry;
  }

  /// Live journal tail stream for brain graph pulses across desktop, popover,
  /// and Creator surfaces scoped to the active brain.
  Stream<List<JournalTailSignal>> Function()? journalFor(String view) {
    final watchJournal =
        _journalOverride ??
        (_client == null
            ? null
            : (String b, int since) => _client.watchJournal(b, since: since));
    if (watchJournal == null ||
        (_readContractOverride == null && _client == null) ||
        (_brainId.isNotEmpty &&
            view.isNotEmpty &&
            view.contains('/') &&
            !view.startsWith('$_brainId/'))) {
      return null;
    }
    final brain = _brainId;
    return () {
      StreamSubscription<List<JournalTailSignal>>? sub;
      var cancelled = false;
      late StreamController<List<JournalTailSignal>> controller;
      controller = StreamController<List<JournalTailSignal>>(
        onListen: () async {
          Object? head;
          try {
            head = (await readContract(
              _debuggerContract,
              'creator/reads',
              'Head',
            ))?['value'];
          } catch (_) {
            if (!controller.isClosed) await controller.close();
            return;
          }
          if (cancelled || head is! num) {
            if (!controller.isClosed) await controller.close();
            return;
          }
          sub = watchJournal(brain, head.toInt()).listen(
            controller.add,
            onError: controller.addError,
            onDone: () {
              if (!controller.isClosed) controller.close();
            },
          );
        },
        onCancel: () {
          cancelled = true;
          final active = sub;
          sub = null;
          return active?.cancel();
        },
      );
      return controller.stream;
    };
  }

  // ── Typed Desktop Commands ───────────────────────────────────────────────

  static const Set<String> _workspaceCommandOps = <String>{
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
  };

  Future<void> dispatchDesktopSignal(
    String signal, [
    Map<String, Object?>? args,
  ]) async {
    final epoch = _epoch;
    try {
      final client = _client;
      final normalized = signal.trim().toLowerCase();
      if (_onActionOverride == null &&
          client != null &&
          _workspaceCommandOps.contains(normalized)) {
        await client.workspaceCommand(
          _brainId,
          operation: signal,
          appId: (args?['app'] ?? args?['appId']) as String?,
          windowId: args?['windowId'] as String?,
          target: args?['target'] as String?,
          tabIndex: args?['tabIndex'] as int?,
          pinned: args?['pinned'] as bool?,
        );
      } else {
        await sendAction(
          ActAction(
            neuron: '$_brainId/apps/desktop',
            target: '.',
            signal: signal,
            args: args,
          ),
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

  // ── Desktop Projection, Settings, Presence & Notifications Lifecycles ────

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
    _syncedStylePreset = null;
    _syncedThemeMode = null;
    _syncedBarLayout = null;
    _syncedDesktopTone = null;
    _syncedBarNotifications = null;
    _syncedBarCompute = null;
    _syncedBarClock = null;
    _syncedAccent = null;
    _syncedDensity = null;
    _syncedRadius = null;
    _syncedMotion = null;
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

  void _subscribeSettings(int epoch) {
    unawaited(_readSettings(epoch));
    if (!hasNodeWatch) return;
    _settingsSub?.cancel();
    _settingsSub = watchNode('os.settings', 'settings').listen((_) {
      if (!_disposed && epoch == _epoch) unawaited(_readSettings(epoch));
    }, onError: (Object _) {});
  }

  static ThemeMode parseThemeMode(String? raw) =>
      switch (raw?.trim().toLowerCase()) {
        'light' => ThemeMode.light,
        'dark' => ThemeMode.dark,
        _ => ThemeMode.system,
      };

  static IcStylePreset? parseStylePreset(String? raw) =>
      switch (raw?.trim().toLowerCase()) {
        'fluent-acrylic' => IcStylePreset.fluentAcrylic,
        'spatial-glass' => IcStylePreset.spatialGlass,
        'cyber-synaptic' => IcStylePreset.cyberSynaptic,
        'warm-paper' || 'intochat' || 'paper' => IcStylePreset.warmPaper,
        'fluent-warm-mica' => IcStylePreset.fluentWarmMica,
        'linear-carbon' => IcStylePreset.linearCarbon,
        'nordic-tactical' => IcStylePreset.nordicTactical,
        _ => null,
      };

  static DesktopTone parseDesktopTone(String? raw) =>
      switch (raw?.trim().toLowerCase()) {
        'sand' => DesktopTone.sand,
        'peat' => DesktopTone.peat,
        'ink' => DesktopTone.ink,
        _ => DesktopTone.cream,
      };

  Future<void> _readSettings(int epoch) async {
    if (_readContractOverride == null && _client == null) return;
    var on = false;
    String? remotePreset;
    String? remoteThemeMode;
    String? remoteBarLayout;
    String? remoteDesktopTone;
    bool? remoteBarNotifications;
    bool? remoteBarCompute;
    bool? remoteBarClock;
    String? remoteAccent;
    String? remoteDensity;
    String? remoteRadius;
    String? remoteMotion;
    try {
      final settings = await readContract(
        _settingsContract,
        'settings',
        'Read',
      );
      final variables = settings?['variables'];
      on =
          variables is List &&
          variables.any(
            (v) =>
                v is Map &&
                v['key'] == 'ino.smart' &&
                '${v['value']}'.toLowerCase() == 'on',
          );
      if (variables is List) {
        bool storedToggle(String key) {
          for (final v in variables) {
            if (v is Map && v['key'] == key) {
              return '${v['value']}'.toLowerCase() == 'true';
            }
          }
          return true;
        }

        String? storedValue(String key) {
          for (final v in variables) {
            if (v is Map && v['key'] == key) {
              final value = '${v['value']}'.trim().toLowerCase();
              return value.isEmpty ? null : value;
            }
          }
          return null;
        }

        remoteBarNotifications = storedToggle(
          'settings.toggle.bar-notifications',
        );
        remoteBarCompute = storedToggle('settings.toggle.bar-compute');
        remoteBarClock = storedToggle('settings.toggle.bar-clock');
        remoteAccent = storedValue('ui.accent');
        remoteDensity = storedValue('ui.density');
        remoteRadius = storedValue('ui.radius');
        remoteMotion = storedValue('ui.motion');
      }
      final presetRaw = settings?['stylePreset'] as String?;
      if (presetRaw != null && presetRaw.trim().isNotEmpty) {
        remotePreset = presetRaw.trim().toLowerCase();
      }
      final themeModeRaw = settings?['themeMode'] as String?;
      if (themeModeRaw != null && themeModeRaw.trim().isNotEmpty) {
        remoteThemeMode = themeModeRaw.trim().toLowerCase();
      }
      final barLayoutRaw = settings?['barLayout'] as String?;
      if (barLayoutRaw != null && barLayoutRaw.trim().isNotEmpty) {
        remoteBarLayout = barLayoutRaw.trim().toLowerCase();
      }
      final desktopToneRaw = settings?['desktopTone'] as String?;
      if (desktopToneRaw != null && desktopToneRaw.trim().isNotEmpty) {
        remoteDesktopTone = desktopToneRaw.trim().toLowerCase();
      }
      final settingsName = (settings?['displayName'] as String?)?.trim();
      if (settingsName != null &&
          settingsName.isNotEmpty &&
          settingsName != 'User' &&
          (_profileDisplayName == null || _profileDisplayName!.isEmpty)) {
        _profileDisplayName = settingsName;
        if (_client != null) {
          _client.displayName = settingsName;
        }
        _notify();
      }
    } catch (_) {
      on = false;
    }
    if (_disposed || epoch != _epoch) return;
    if (remotePreset != null && remotePreset != _syncedStylePreset) {
      _syncedStylePreset = remotePreset;
      // The C# aggregate resolves an unknown stored id to Warm Paper; mirror
      // that instead of leaving the previous identity painted indefinitely.
      final parsed = parseStylePreset(remotePreset) ?? IcStylePreset.warmPaper;
      _onRemoteStylePresetCallback?.call(parsed);
    }
    if (remoteThemeMode != null && remoteThemeMode != _syncedThemeMode) {
      _syncedThemeMode = remoteThemeMode;
      _onRemoteThemeModeCallback?.call(parseThemeMode(remoteThemeMode));
    }
    if (remoteBarLayout != null && remoteBarLayout != _syncedBarLayout) {
      _syncedBarLayout = remoteBarLayout;
      _onRemoteBarLayoutCallback?.call(BarLayout.fromId(remoteBarLayout));
    }
    if (remoteDesktopTone != null && remoteDesktopTone != _syncedDesktopTone) {
      _syncedDesktopTone = remoteDesktopTone;
      _onRemoteDesktopToneCallback?.call(parseDesktopTone(remoteDesktopTone));
    }
    if (remoteBarNotifications != null &&
        remoteBarNotifications != _syncedBarNotifications) {
      _syncedBarNotifications = remoteBarNotifications;
      _onRemoteBarNotificationsCallback?.call(remoteBarNotifications);
    }
    if (remoteBarCompute != null && remoteBarCompute != _syncedBarCompute) {
      _syncedBarCompute = remoteBarCompute;
      _onRemoteBarComputeCallback?.call(remoteBarCompute);
    }
    if (remoteBarClock != null && remoteBarClock != _syncedBarClock) {
      _syncedBarClock = remoteBarClock;
      _onRemoteBarClockCallback?.call(remoteBarClock);
    }
    if (remoteAccent != null ||
        remoteDensity != null ||
        remoteRadius != null ||
        remoteMotion != null) {
      final changed =
          remoteAccent != _syncedAccent ||
          remoteDensity != _syncedDensity ||
          remoteRadius != _syncedRadius ||
          remoteMotion != _syncedMotion;
      _syncedAccent = remoteAccent ?? _syncedAccent;
      _syncedDensity = remoteDensity ?? _syncedDensity;
      _syncedRadius = remoteRadius ?? _syncedRadius;
      _syncedMotion = remoteMotion ?? _syncedMotion;
      if (changed) {
        _onRemoteAppearanceExtrasCallback?.call((
          accent: _syncedAccent,
          density: _syncedDensity,
          radius: _syncedRadius,
          motion: _syncedMotion,
        ));
      }
    }
    if (on == _smart) return;
    _smart = on;
    if (!on) {
      _presenceState = null;
      if (_client == null) _unreadNotifications = 0;
      _presenceSub?.cancel();
      _presenceSub = null;
      _presenceReopen?.cancel();
      _presenceReopen = null;
      _notify();
      return;
    }
    _notify();
    _subscribePresence(epoch);
    unawaited(_readPresence(epoch));
  }

  void _subscribePresence(int epoch) {
    _presenceSub?.cancel();
    _presenceSub = null;
    if (!hasNodeWatch) return;
    _presenceSub = watchNode('ino.presence', 'ino/presence').listen(
      (_) {
        if (!_disposed && epoch == _epoch) unawaited(_readPresence(epoch));
      },
      onError: (Object _) => _presenceDropped(epoch),
      onDone: () => _presenceDropped(epoch),
    );
  }

  void _presenceDropped(int epoch) {
    if (_disposed || epoch != _epoch || !_smart) return;
    _presenceController.add(
      const Presence(state: PresenceState.disconnected, revision: -1),
    );
    _presenceState = PresenceState.disconnected;
    _notify();
    _presenceReopen ??= Timer(reconnectDelay, () {
      _presenceReopen = null;
      if (_disposed || epoch != _epoch || !_smart) return;
      _subscribePresence(epoch);
      unawaited(_readPresence(epoch));
    });
  }

  Future<void> _readPresence(int epoch) async {
    try {
      final json = await readContract(
        _presenceContract,
        'ino/presence',
        'Read',
      );
      if (json == null || _disposed || epoch != _epoch || !_smart) return;
      final presence = Presence.fromJson(json);
      _presenceController.add(presence);
      _presenceState = presence.state;
      _notify();
    } catch (_) {
      // Next change signal reads again.
    }
    await _readApprovals(epoch);
  }

  Future<void> _readApprovals(int epoch) async {
    var count = 0;
    try {
      final reply = await readContract(
        _approvalsContract,
        'approvals/index',
        'Pending',
      );
      final pending = reply?['value'];
      count = pending is List ? pending.length : 0;
    } catch (_) {
      count = 0;
    }
    if (!_disposed && epoch == _epoch && _smart && _client == null) {
      _unreadNotifications = count;
      _notify();
    }
  }

  void _subscribeProfile(int epoch) {
    unawaited(refreshPersonalProfile());
    _profileSub?.cancel();
    _profileSub = null;
    if (_watchSignalOverride == null &&
        (_client == null || !_client.grpcLive)) {
      return;
    }
    try {
      _profileSub =
          watchSignal(_profileContract, 'profile', 'os.profile.changed').listen(
            (_) {
              if (!_disposed && epoch == _epoch) {
                unawaited(refreshPersonalProfile());
              }
            },
            onError: (Object _) {},
          );
    } catch (_) {}
  }

  Future<void> refreshPersonalProfile() async {
    if (_readContractOverride == null &&
        _callNeuronOverride == null &&
        _client == null) {
      return;
    }
    final epoch = _epoch;
    try {
      final raw = await callNeuron(
        _profileContract,
        'profile',
        'Read',
        const [],
      );
      if (_disposed || epoch != _epoch || raw == null) return;
      final inner = (raw['value'] is Map)
          ? Map<String, dynamic>.from(raw['value'] as Map)
          : raw;
      final name = (inner['displayName'] as String?)?.trim();
      final avatar = (inner['avatarUrl'] as String?)?.trim();
      final handle = (inner['handle'] as String?)?.trim();
      final rawBio = (inner['bio'] as String?) ?? '';
      final rawPinned = (inner['pinnedApps'] is List)
          ? [
              for (final p in inner['pinnedApps'] as List)
                if (p is String) p,
            ]
          : const <String>[];
      final sessionName = _client?.displayName?.trim();
      final sessionAvatar = _client?.avatarUrl?.trim();
      final shouldSeedName =
          (name == null || name.isEmpty || name == 'User') &&
          sessionName != null &&
          sessionName.isNotEmpty &&
          !sessionName.startsWith('ext-') &&
          !sessionName.startsWith('try-');
      final shouldSeedAvatar =
          (avatar == null || avatar.isEmpty) &&
          sessionAvatar != null &&
          sessionAvatar.isNotEmpty;
      if (shouldSeedName || shouldSeedAvatar) {
        final seededName = shouldSeedName ? sessionName : (name ?? 'User');
        final seededAvatar = shouldSeedAvatar ? sessionAvatar : (avatar ?? '');
        try {
          await callNeuron(_profileContract, 'profile', 'UpdateProfile', [
            handle ?? 'user',
            seededName,
            rawBio,
            rawPinned,
            seededAvatar,
          ]);
        } catch (_) {}
        if (shouldSeedName) {
          _profileDisplayName = seededName;
        }
        if (shouldSeedAvatar) {
          _profileAvatarUrl = seededAvatar;
        }
        if (handle != null && handle.isNotEmpty) {
          _profileHandle = handle;
        }
        _notify();
        return;
      }

      var changed = false;
      if (name != null &&
          name.isNotEmpty &&
          name != 'User' &&
          name != _profileDisplayName) {
        _profileDisplayName = name;
        if (_client != null) _client.displayName = name;
        changed = true;
      }
      if (avatar != null && avatar.isNotEmpty && avatar != _profileAvatarUrl) {
        _profileAvatarUrl = avatar;
        if (_client != null) _client.avatarUrl = avatar;
        changed = true;
      }
      if (handle != null && handle.isNotEmpty && handle != _profileHandle) {
        _profileHandle = handle;
        changed = true;
      }
      if (changed) _notify();
    } catch (_) {}
  }

  void _subscribeNotifications(int epoch) {
    _notificationsSub?.cancel();
    _notificationsSub = null;
    if (_watchSignalOverride == null &&
        (_client == null || !_client.grpcLive)) {
      return;
    }
    try {
      _notificationsSub =
          watchSignal(
            _notificationsContract,
            'inbox',
            'NotificationSent',
          ).listen((_) {
            if (!_disposed && epoch == _epoch) {
              unawaited(loadNotifications());
            }
          }, onError: (Object _) {});
    } catch (_) {
      // Live watch is optional; opening the popover refreshes over HTTP.
    }
  }

  Future<void> loadCompute({bool notifyStart = true}) async {
    final client = _client;
    if (client == null || _disposed) return;
    final epoch = _epoch;
    final brain = _brainId;
    if (!_computeLoaded) {
      _computeLoading = true;
      if (notifyStart) _notify();
    }
    try {
      final now = DateTime.now();
      final dayStart = DateTime(now.year, now.month, now.day);
      final summary = await client.readCompute(
        brain,
        by: 'app',
        since: dayStart,
      );
      if (_disposed || epoch != _epoch) return;
      _computeSummary = summary;
      _computeLoaded = true;
      _computeLoading = false;
      _notify();
    } catch (_) {
      if (_disposed || epoch != _epoch) return;
      _computeLoading = false;
      _notify();
    }
  }

  Future<void> loadNotifications({bool notifyStart = true}) async {
    final client = _client;
    if (client == null || _disposed) return;
    final epoch = _epoch;
    final brain = _brainId;
    if (!_notificationsLoaded) {
      _notificationsLoading = true;
      if (notifyStart) _notify();
    }
    try {
      final result = await client.listNotifications(brain);
      if (_disposed || epoch != _epoch) return;
      _notifications = result.items;
      _unreadNotifications = result.unreadCount;
      _notificationsLoaded = true;
      _notificationsLoading = false;
      _notify();
    } catch (_) {
      if (_disposed || epoch != _epoch) return;
      _notificationsLoading = false;
      _notify();
    }
  }

  void markNotificationRead(String id) {
    var decremented = false;
    _notifications = [
      for (final item in _notifications)
        if (item.id == id && !item.read)
          (() {
            decremented = true;
            return item.copyWith(read: true);
          })()
        else
          item,
    ];
    if (decremented && _unreadNotifications > 0) {
      _unreadNotifications--;
    }
    _notify();
    final client = _client;
    if (client == null) return;
    final epoch = _epoch;
    unawaited(
      client
          .markNotificationRead(_brainId, id)
          .then((_) {
            if (!_disposed && epoch == _epoch) return loadNotifications();
          })
          .catchError((Object _) {}),
    );
  }

  void markAllNotificationsRead() {
    _notifications = [
      for (final item in _notifications)
        item.read ? item : item.copyWith(read: true),
    ];
    _unreadNotifications = 0;
    _notify();
    final client = _client;
    if (client == null) return;
    final epoch = _epoch;
    unawaited(
      client
          .markAllNotificationsRead(_brainId)
          .then((_) {
            if (!_disposed && epoch == _epoch) return loadNotifications();
          })
          .catchError((Object _) {}),
    );
  }

  void clearNotifications() {
    _notifications = const [];
    _unreadNotifications = 0;
    _notify();
    final client = _client;
    if (client == null) return;
    final epoch = _epoch;
    unawaited(
      client
          .clearNotifications(_brainId)
          .then((_) {
            if (!_disposed && epoch == _epoch) return loadNotifications();
          })
          .catchError((Object _) {}),
    );
  }

  void _notify() {
    if (!_disposed) notifyListeners();
  }

  @override
  void dispose() {
    if (_disposed) return;
    _disposed = true;
    _epoch++;
    _teardownDesktopSubscriptions();
    unawaited(_presenceController.close());
    super.dispose();
  }
}

/// Provides the active [BrainSessionController] down the shell host tree
/// (`WorkspaceApp` -> `LiveDesktopShell` -> `ViewHost` -> `ApplicationSurface`)
/// without prop-drilling transport or capability closures.
class BrainSessionScope extends InheritedNotifier<BrainSessionController> {
  const BrainSessionScope({
    super.key,
    required BrainSessionController controller,
    required super.child,
  }) : super(notifier: controller);

  static BrainSessionController of(BuildContext context) {
    final scope = context
        .dependOnInheritedWidgetOfExactType<BrainSessionScope>();
    assert(scope != null, 'No BrainSessionScope found in widget tree.');
    return scope!.notifier!;
  }

  static BrainSessionController? maybeOf(BuildContext context) =>
      context.dependOnInheritedWidgetOfExactType<BrainSessionScope>()?.notifier;

  /// Non-subscribing O(1) lookup for widgets that only invoke controller
  /// transport/capability methods (e.g. [ViewHost], [ApplicationSurface])
  /// without rebuilding on desktop projection or notification updates.
  static BrainSessionController? readOf(BuildContext context) =>
      context.getInheritedWidgetOfExactType<BrainSessionScope>()?.notifier;
}
