import 'dart:async';
import 'dart:convert';

import 'package:flutter/material.dart' show ThemeMode;
import 'package:flutter/widgets.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';

import '../core/neuron_method_caller.dart';
import 'package:intochat_os_flutter_shell/src/primitives/app_icon/ic_app_icon.dart' show IcAppIcon;
import 'package:intochat_os_flutter_shell/src/primitives/app_icon/smart_app_tile_spec.dart';
import '../nodes/node_context.dart';
import 'ui_appearance_projection.dart';
import '../theme/tokens/ui_tokens.dart' show DesktopTone, IcStylePreset;
import 'brain_transport.dart';
import 'shell_activation.dart';

part 'brain_session_controller_catalog.dart';
part 'brain_session_controller_desktop.dart';
part 'brain_session_controller_inbox.dart';
part 'brain_session_controller_rpc.dart';
part 'brain_session_controller_sync.dart';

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

class BrainSessionController extends ChangeNotifier {
  BrainSessionController({
    required this._brainId,
    this._client,
    BrainTransport? transport,
    DesktopProjectionLoader? loadProjection,
    NeuronLoader? loadNode,
    Stream<void> Function(String kind, String name)? watchNode,
    NeuronSignalWatcher? watchSignal,
    NeuronMethodCaller? callNeuron,
    BrainSignalSender? sendSignal,
    BrainSignalAsker? askSignal,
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
    void Function(Object error)? onDesktopActionError,
    this.reconnectDelay = const Duration(seconds: 2),
    bool desktopEnabled = false,
  }) : _transport =
           transport ??
           (_client == null ? null : ClientBrainTransport(_client)),
       _loadProjectionOverride = loadProjection,
       _loadNodeOverride = loadNode,
       _watchNodeOverride = watchNode,
       _watchSignalOverride = watchSignal,
       _callNeuronOverride = callNeuron,
       _sendSignalOverride = sendSignal,
       _askSignalOverride = askSignal,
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
       _onDesktopActionErrorCallback = onDesktopActionError {
    if (desktopEnabled) {
      enableDesktopSession(true);
    }
  }

  static const _settingsContract = 'IntoChat.OS.Modules.Apps.IUserSettings';
  static const _profileContract = 'os.profile';
  static const _presenceContract = 'IntoChat.OS.Modules.Apps.IPresence';
  static const _approvalsContract =
      'IntoChat.OS.Modules.Apps.Approvals.IApprovals';
  static const _notificationsContract =
      'IntoChat.OS.Modules.Notifications.INotificationsInbox';
  static const _debuggerContract =
      'IntoChat.OS.Modules.Apps.Debugger.IDebuggerReads';

  final UiAppearanceProjection preferences = UiAppearanceProjection();

  final IntoChatOSUiClient? _client;
  final BrainTransport? _transport;
  final DesktopProjectionLoader? _loadProjectionOverride;
  final NeuronLoader? _loadNodeOverride;
  final Stream<void> Function(String kind, String name)? _watchNodeOverride;
  final NeuronSignalWatcher? _watchSignalOverride;
  final NeuronMethodCaller? _callNeuronOverride;
  final BrainSignalSender? _sendSignalOverride;
  final BrainSignalAsker? _askSignalOverride;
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
  final void Function(Object error)? _onDesktopActionErrorCallback;

  final Duration reconnectDelay;

  String _brainId;
  int _epoch = 0;
  bool _disposed = false;
  bool _desktopEnabled = false;
  Set<String> _installedApps;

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
  final StreamController<Presence> _presenceController =
      StreamController<Presence>.broadcast();

  List<OsNotificationItem> _notifications = const [];
  int _unreadNotifications = 0;
  bool _notificationsLoaded = false;
  bool _notificationsLoading = false;
  final Set<String> _dismissedCallNotifications = <String>{};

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

  String? get profileDisplayName => _profileDisplayName;
  String? get profileAvatarUrl => _profileAvatarUrl;
  String? get profileHandle => _profileHandle;

  String get brainId => _brainId;
  IntoChatOSUiClient? get client => _client;
  BrainTransport? get transport => _transport;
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

  static ({
    String? conversationId,
    String? hostBrain,
    String? roomId,
    bool video,
  })
  parseIncomingCallActionUrl(String? actionUrl) =>
      _parseIncomingCallActionUrlImpl(actionUrl);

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

  static BrainSessionController? readOf(BuildContext context) =>
      context.getInheritedWidgetOfExactType<BrainSessionScope>()?.notifier;
}
