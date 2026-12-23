// This is a generated file - do not edit.
//
// Generated from the C# wire records by DartWireModelsFacts (IntoChat.OS.Architecture.Tests.Unit).

// ignore_for_file: prefer_const_constructors, unused_element

import '../nodes/node_models.g.dart' show AppLaunch;

Map<String, dynamic> _map(Object? value) =>
    value is Map ? Map<String, dynamic>.from(value) : const <String, dynamic>{};

List<Object?> _list(Object? value) => value is List ? value : const [];

String _string(Object? value, [String fallback = '']) =>
    value is String ? value : fallback;

String? _stringOrNull(Object? value) => value is String ? value : null;

double _double(Object? value, [double fallback = 0]) =>
    value is num ? value.toDouble() : fallback;

double? _doubleOrNull(Object? value) => value is num ? value.toDouble() : null;

int _int(Object? value, [int fallback = 0]) =>
    value is num ? value.toInt() : fallback;

int? _intOrNull(Object? value) => value is num ? value.toInt() : null;

bool _bool(Object? value, [bool fallback = false]) =>
    value is bool ? value : fallback;

bool? _boolOrNull(Object? value) => value is bool ? value : null;

T _enum<T extends Enum>(List<T> values, Object? value) =>
    _enumOrNull(values, value) ?? values.first;

T? _enumOrNull<T extends Enum>(List<T> values, Object? value) {
  if (value is num) {
    final index = value.toInt();
    return index >= 0 && index < values.length ? values[index] : null;
  }
  final name = '$value'.toLowerCase();
  for (final candidate in values) {
    if (candidate.name.toLowerCase() == name) {
      return candidate;
    }
  }
  return null;
}

DateTime? _dateTimeOrNull(Object? value) =>
    value is String ? DateTime.tryParse(value) : null;

DateTime _dateTime(Object? value) =>
    _dateTimeOrNull(value) ??
    DateTime.fromMillisecondsSinceEpoch(0, isUtc: true);

String? _dateTimeJson(DateTime? value) {
  if (value == null) {
    return null;
  }
  final utc = value.toUtc();
  String two(int n) => n.toString().padLeft(2, '0');
  final fraction =
      '${(utc.millisecond * 1000 + utc.microsecond).toString().padLeft(6, '0')}0'
          .replaceFirst(RegExp(r'0+$'), '');
  return '${utc.year.toString().padLeft(4, '0')}-${two(utc.month)}-${two(utc.day)}'
      'T${two(utc.hour)}:${two(utc.minute)}:${two(utc.second)}'
      '${fraction.isEmpty ? '' : '.$fraction'}+00:00';
}

enum ApprovalKind {
  flowStep('FlowStep'),
  synapseStaged('SynapseStaged'),
  storageWrite('StorageWrite'),
  grant('Grant'),
  other('Other');

  const ApprovalKind(this.wire);
  final String wire;

  static ApprovalKind fromWire(String value) => values.firstWhere(
    (e) => e.wire == value,
    orElse: () => throw FormatException('Unknown ApprovalKind', value),
  );
}

enum BrainKind { personal, circle }

enum CostKind { model, script, http, storage, operation, externalProvider }

enum ExternalCallOutcomeKind {
  succeeded,
  httpFailed,
  transportFailed,
  cancelledBeforeDispatch,
  cancelledAfterDispatch,
  uncertain,
}

enum ExternalCallState {
  reserved,
  dispatchStarted,
  outcomeKnown,
  settled,
  cancelledBeforeDispatch,
  uncertain,
}

enum ExternalChargePolicy {
  unspecified,
  everyDispatchedAttempt,
  successfulResponse,
  informational,
}

enum FocusTone {
  info('Info'),
  success('Success'),
  warning('Warning'),
  critical('Critical');

  const FocusTone(this.wire);
  final String wire;

  static FocusTone fromWire(String value) => values.firstWhere(
    (e) => e.wire == value,
    orElse: () => throw FormatException('Unknown FocusTone', value),
  );
}

enum FundingKind { local, ownConnection, integration, circle }

enum OsNotificationPriority { low, normal, high, urgent }

enum PresenceState {
  idle('Idle'),
  listening('Listening'),
  working('Working'),
  searching('Searching'),
  waiting('Waiting'),
  attention('Attention'),
  paused('Paused'),
  disconnected('Disconnected');

  const PresenceState(this.wire);
  final String wire;

  static PresenceState fromWire(String value) => values.firstWhere(
    (e) => e.wire == value,
    orElse: () => throw FormatException('Unknown PresenceState', value),
  );
}

enum PricingStatus { unknown, unpriced, known }

enum TraceDetailStatus { complete, incomplete, expired, detailUnavailable }

final class Approval {
  const Approval({
    required this.planId,
    required this.kind,
    required this.subject,
    required this.title,
    required this.detail,
    required this.requested,
    required this.expires,
    required this.traceId,
  });

  final String planId;
  final ApprovalKind kind;
  final String subject;
  final String title;
  final String detail;
  final DateTime requested;
  final DateTime expires;
  final String traceId;

  factory Approval.fromJson(Map<String, dynamic> json) => Approval(
    planId: _string(json['planId']),
    kind: ApprovalKind.fromWire(_string(json['kind'])),
    subject: _string(json['subject']),
    title: _string(json['title']),
    detail: _string(json['detail']),
    requested: _dateTime(json['requested']),
    expires: _dateTime(json['expires']),
    traceId: _string(json['traceId']),
  );

  Map<String, Object?> toJson() => {
    'planId': planId,
    'kind': kind.wire,
    'subject': subject,
    'title': title,
    'detail': detail,
    'requested': _dateTimeJson(requested),
    'expires': _dateTimeJson(expires),
    'traceId': traceId,
  };
}

final class BrainEntry {
  const BrainEntry({required this.id, required this.kind});

  final String id;
  final BrainKind kind;

  factory BrainEntry.fromJson(Map<String, dynamic> json) => BrainEntry(
    id: _string(json['id']),
    kind: _enum(BrainKind.values, json['kind']),
  );

  Map<String, Object?> toJson() => {'id': id, 'kind': kind.index};
}

final class ComputeCost {
  const ComputeCost({
    required this.traceId,
    required this.costId,
    required this.kind,
    required this.item,
    this.quantity = 0,
    required this.unit,
    this.micros = 0,
    this.synapse,
    this.app,
    this.neuron,
    required this.at,
    this.listPriceMicros,
    this.estimatedListPriceMicros,
    this.pricingStatus,
    this.tariffVersion,
    this.fundingKind,
    this.outcome,
    this.invocationId,
    this.attemptState,
    this.providerRequestId,
    this.chargePolicy,
  });

  final String traceId;
  final String costId;
  final CostKind kind;
  final String item;
  final double quantity;
  final String unit;
  final int micros;
  final String? synapse;
  final String? app;
  final String? neuron;
  final DateTime at;
  final int? listPriceMicros;
  final int? estimatedListPriceMicros;
  final PricingStatus? pricingStatus;
  final String? tariffVersion;
  final FundingKind? fundingKind;
  final ExternalCallOutcomeKind? outcome;
  final String? invocationId;
  final ExternalCallState? attemptState;
  final String? providerRequestId;
  final ExternalChargePolicy? chargePolicy;

  factory ComputeCost.fromJson(Map<String, dynamic> json) => ComputeCost(
    traceId: _string(json['traceId']),
    costId: _string(json['costId']),
    kind: _enum(CostKind.values, json['kind']),
    item: _string(json['item']),
    quantity: _double(json['quantity']),
    unit: _string(json['unit']),
    micros: _int(json['micros']),
    synapse: _stringOrNull(json['synapse']),
    app: _stringOrNull(json['app']),
    neuron: _stringOrNull(json['neuron']),
    at: _dateTime(json['at']),
    listPriceMicros: _intOrNull(json['listPriceMicros']),
    estimatedListPriceMicros: _intOrNull(json['estimatedListPriceMicros']),
    pricingStatus: _enumOrNull(PricingStatus.values, json['pricingStatus']),
    tariffVersion: _stringOrNull(json['tariffVersion']),
    fundingKind: _enumOrNull(FundingKind.values, json['fundingKind']),
    outcome: _enumOrNull(ExternalCallOutcomeKind.values, json['outcome']),
    invocationId: _stringOrNull(json['invocationId']),
    attemptState: _enumOrNull(ExternalCallState.values, json['attemptState']),
    providerRequestId: _stringOrNull(json['providerRequestId']),
    chargePolicy: _enumOrNull(
      ExternalChargePolicy.values,
      json['chargePolicy'],
    ),
  );

  Map<String, Object?> toJson() => {
    'traceId': traceId,
    'costId': costId,
    'kind': kind.index,
    'item': item,
    'quantity': quantity,
    'unit': unit,
    'micros': micros,
    'synapse': synapse,
    'app': app,
    'neuron': neuron,
    'at': _dateTimeJson(at),
    'listPriceMicros': listPriceMicros,
    'estimatedListPriceMicros': estimatedListPriceMicros,
    'pricingStatus': pricingStatus?.index,
    'tariffVersion': tariffVersion,
    'fundingKind': fundingKind?.index,
    'outcome': outcome?.index,
    'invocationId': invocationId,
    'attemptState': attemptState?.index,
    'providerRequestId': providerRequestId,
    'chargePolicy': chargePolicy?.index,
  };
}

final class ComputeTracePage {
  const ComputeTracePage({
    this.rows = const [],
    this.chargedMicros = 0,
    this.knownListPriceMicros = 0,
    this.unpricedCount = 0,
    this.pendingCount = 0,
    this.unknownCount = 0,
    this.snapshotWatermark = 0,
    this.continuationToken,
    this.status = TraceDetailStatus.detailUnavailable,
  });

  final List<ComputeCost> rows;
  final int chargedMicros;
  final int knownListPriceMicros;
  final int unpricedCount;
  final int pendingCount;
  final int unknownCount;
  final int snapshotWatermark;
  final String? continuationToken;
  final TraceDetailStatus status;

  factory ComputeTracePage.fromJson(Map<String, dynamic> json) =>
      ComputeTracePage(
        rows: [
          for (final item in _list(json['rows']))
            ComputeCost.fromJson(_map(item)),
        ],
        chargedMicros: _int(json['chargedMicros']),
        knownListPriceMicros: _int(json['knownListPriceMicros']),
        unpricedCount: _int(json['unpricedCount']),
        pendingCount: _int(json['pendingCount']),
        unknownCount: _int(json['unknownCount']),
        snapshotWatermark: _int(json['snapshotWatermark']),
        continuationToken: _stringOrNull(json['continuationToken']),
        status:
            _enumOrNull(TraceDetailStatus.values, json['status']) ??
            TraceDetailStatus.detailUnavailable,
      );

  Map<String, Object?> toJson() => {
    'rows': [for (final item in rows) item.toJson()],
    'chargedMicros': chargedMicros,
    'knownListPriceMicros': knownListPriceMicros,
    'unpricedCount': unpricedCount,
    'pendingCount': pendingCount,
    'unknownCount': unknownCount,
    'snapshotWatermark': snapshotWatermark,
    'continuationToken': continuationToken,
    'status': status.index,
  };
}

final class DesktopAppTile {
  const DesktopAppTile({
    required this.id,
    required this.title,
    this.icon,
    this.category,
    this.dock,
    this.launch = AppLaunch.windowed,
    this.kind = 'compiled',
    this.description,
    this.publisher,
    this.version,
    this.updateAvailable = false,
    this.capabilityCount = 0,
  });

  final String id;
  final String title;
  final String? icon;
  final String? category;
  final int? dock;
  final AppLaunch launch;
  final String kind;
  final String? description;
  final String? publisher;
  final String? version;
  final bool updateAvailable;
  final int capabilityCount;

  factory DesktopAppTile.fromJson(Map<String, dynamic> json) => DesktopAppTile(
    id: _string(json['id']),
    title: _string(json['title']),
    icon: _stringOrNull(json['icon']),
    category: _stringOrNull(json['category']),
    dock: _intOrNull(json['dock']),
    launch: _enumOrNull(AppLaunch.values, json['launch']) ?? AppLaunch.windowed,
    kind: _stringOrNull(json['kind']) ?? 'compiled',
    description: _stringOrNull(json['description']),
    publisher: _stringOrNull(json['publisher']),
    version: _stringOrNull(json['version']),
    updateAvailable: _bool(json['updateAvailable']),
    capabilityCount: _int(json['capabilityCount']),
  );

  Map<String, Object?> toJson() => {
    'id': id,
    'title': title,
    'icon': icon,
    'category': category,
    'dock': dock,
    'launch': launch.index,
    'kind': kind,
    'description': description,
    if (publisher != null) 'publisher': publisher,
    if (version != null) 'version': version,
    if (updateAvailable) 'updateAvailable': updateAvailable,
    if (capabilityCount != 0) 'capabilityCount': capabilityCount,
  };
}

final class DesktopShellProjection {
  const DesktopShellProjection({
    this.windows = const [],
    this.focusedViewId,
    this.pins = const [],
    this.tiles = const [],
    this.openWidgets = const [],
    this.stylePreset = 'warm-paper',
    this.barLayout = 'floating-glass',
    this.layoutMode = 'smart-desktop',
    this.isNarrow = false,
    this.pinVault,
    this.companionMascotId = 'ino',
    this.companionOrbEnabled = true,
  });

  final List<DesktopWindowProjection> windows;
  final String? focusedViewId;
  final List<String> pins;
  final List<DesktopAppTile> tiles;
  final List<String> openWidgets;
  final String stylePreset;
  final String barLayout;
  final String layoutMode;
  final bool isNarrow;
  final PinVaultStatusSnapshot? pinVault;
  final String companionMascotId;
  final bool companionOrbEnabled;

  factory DesktopShellProjection.fromJson(Map<String, dynamic> json) =>
      DesktopShellProjection(
        windows: [
          for (final item in _list(json['windows']))
            DesktopWindowProjection.fromJson(_map(item)),
        ],
        focusedViewId: _stringOrNull(json['focusedViewId']),
        pins: [for (final item in _list(json['pins'])) _string(item)],
        tiles: [
          for (final item in _list(json['tiles']))
            DesktopAppTile.fromJson(_map(item)),
        ],
        openWidgets: [
          for (final item in _list(json['openWidgets'])) _string(item),
        ],
        stylePreset: _stringOrNull(json['stylePreset']) ?? 'warm-paper',
        barLayout: _stringOrNull(json['barLayout']) ?? 'floating-glass',
        layoutMode: _string(json['layoutMode'], 'smart-desktop'),
        isNarrow: _bool(json['isNarrow']),
        pinVault: json['pinVault'] is Map
            ? PinVaultStatusSnapshot.fromJson(_map(json['pinVault']))
            : null,
        companionMascotId: _stringOrNull(json['companionMascotId']) ?? 'ino',
        companionOrbEnabled: _bool(json['companionOrbEnabled'], true),
      );

  Map<String, Object?> toJson() => {
    'windows': [for (final item in windows) item.toJson()],
    'focusedViewId': focusedViewId,
    'pins': [for (final item in pins) item],
    'tiles': [for (final item in tiles) item.toJson()],
    'openWidgets': [for (final item in openWidgets) item],
    'stylePreset': stylePreset,
    'barLayout': barLayout,
    'layoutMode': layoutMode,
    'isNarrow': isNarrow,
    if (pinVault != null) 'pinVault': pinVault?.toJson(),
    'companionMascotId': companionMascotId,
    'companionOrbEnabled': companionOrbEnabled,
  };
}

final class DesktopTabProjection {
  const DesktopTabProjection({
    required this.id,
    required this.appId,
    required this.title,
    this.selected = false,
  });

  final String id;
  final String appId;
  final String title;
  final bool selected;

  factory DesktopTabProjection.fromJson(Map<String, dynamic> json) =>
      DesktopTabProjection(
        id: _string(json['id']),
        appId: _string(json['appId']),
        title: _string(json['title']),
        selected: _bool(json['selected']),
      );

  Map<String, Object?> toJson() => {
    'id': id,
    'appId': appId,
    'title': title,
    'selected': selected,
  };
}

final class DesktopWindowProjection {
  const DesktopWindowProjection({
    required this.id,
    required this.appId,
    required this.title,
    required this.viewportUri,
    this.tabs = const [],
    required this.activeTabId,
    this.isPinned = false,
    this.isFavourite = false,
  });

  final String id;
  final String appId;
  final String title;
  final String viewportUri;
  final List<DesktopTabProjection> tabs;
  final String activeTabId;
  final bool isPinned;
  final bool isFavourite;

  factory DesktopWindowProjection.fromJson(Map<String, dynamic> json) =>
      DesktopWindowProjection(
        id: _string(json['id']),
        appId: _string(json['appId']),
        title: _string(json['title']),
        viewportUri: _string(json['viewportUri']),
        tabs: [
          for (final item in _list(json['tabs']))
            DesktopTabProjection.fromJson(_map(item)),
        ],
        activeTabId: _string(json['activeTabId']),
        isPinned: _bool(json['isPinned']),
        isFavourite: _bool(json['isFavourite']),
      );

  Map<String, Object?> toJson() => {
    'id': id,
    'appId': appId,
    'title': title,
    'viewportUri': viewportUri,
    'tabs': [for (final item in tabs) item.toJson()],
    'activeTabId': activeTabId,
    'isPinned': isPinned,
    'isFavourite': isFavourite,
  };
}

final class Focus {
  const Focus({
    required this.target,
    required this.tone,
    required this.reason,
    this.action,
  });

  final String target;
  final FocusTone tone;
  final String reason;
  final FocusAction? action;

  factory Focus.fromJson(Map<String, dynamic> json) => Focus(
    target: _string(json['target']),
    tone: FocusTone.fromWire(_string(json['tone'])),
    reason: _string(json['reason']),
    action: json['action'] is Map
        ? FocusAction.fromJson(_map(json['action']))
        : null,
  );

  Map<String, Object?> toJson() => {
    'target': target,
    'tone': tone.wire,
    'reason': reason,
    'action': action?.toJson(),
  };
}

final class FocusAction {
  const FocusAction({required this.kind, required this.argument});

  final String kind;
  final String argument;

  factory FocusAction.fromJson(Map<String, dynamic> json) => FocusAction(
    kind: _string(json['kind']),
    argument: _string(json['argument']),
  );

  Map<String, Object?> toJson() => {'kind': kind, 'argument': argument};
}

final class OsNotificationItem {
  const OsNotificationItem({
    required this.id,
    required this.brainId,
    this.sourceApp = 'os',
    required this.title,
    required this.body,
    this.priority = OsNotificationPriority.normal,
    this.category,
    this.actionUrl,
    this.read = false,
    required this.createdUtc,
    this.readUtc,
  });

  final String id;
  final String brainId;
  final String sourceApp;
  final String title;
  final String body;
  final OsNotificationPriority priority;
  final String? category;
  final String? actionUrl;
  final bool read;
  final DateTime createdUtc;
  final DateTime? readUtc;

  factory OsNotificationItem.fromJson(Map<String, dynamic> json) =>
      OsNotificationItem(
        id: _string(json['id']),
        brainId: _string(json['brainId']),
        sourceApp: _stringOrNull(json['sourceApp']) ?? 'os',
        title: _string(json['title']),
        body: _string(json['body']),
        priority:
            _enumOrNull(OsNotificationPriority.values, json['priority']) ??
            OsNotificationPriority.normal,
        category: _stringOrNull(json['category']),
        actionUrl: _stringOrNull(json['actionUrl']),
        read: _bool(json['read']),
        createdUtc:
            _dateTimeOrNull(json['createdUtc']) ?? DateTime.now().toUtc(),
        readUtc: _dateTimeOrNull(json['readUtc']),
      );

  Map<String, Object?> toJson() => {
    'id': id,
    'brainId': brainId,
    'sourceApp': sourceApp,
    'title': title,
    'body': body,
    'priority': priority.index,
    'category': category,
    'actionUrl': actionUrl,
    'read': read,
    'createdUtc': _dateTimeJson(createdUtc),
    'readUtc': _dateTimeJson(readUtc),
  };
}

final class PinVaultEntryMeta {
  const PinVaultEntryMeta({
    required this.name,
    this.receiverPresent,
    this.unlockedInRam = false,
  });

  final String name;
  final bool? receiverPresent;
  final bool unlockedInRam;

  factory PinVaultEntryMeta.fromJson(Map<String, dynamic> json) =>
      PinVaultEntryMeta(
        name: _string(json['name']),
        receiverPresent: _boolOrNull(json['receiverPresent']),
        unlockedInRam: _bool(json['unlockedInRam']),
      );

  Map<String, Object?> toJson() => {
    'name': name,
    'receiverPresent': receiverPresent,
    'unlockedInRam': unlockedInRam,
  };
}

final class PinVaultStatusSnapshot {
  const PinVaultStatusSnapshot({this.version = 0, this.entries = const []});

  final int version;
  final List<PinVaultEntryMeta> entries;

  factory PinVaultStatusSnapshot.fromJson(Map<String, dynamic> json) =>
      PinVaultStatusSnapshot(
        version: _int(json['version']),
        entries: [
          for (final item in _list(json['entries']))
            PinVaultEntryMeta.fromJson(_map(item)),
        ],
      );

  Map<String, Object?> toJson() => {
    'version': version,
    'entries': [for (final item in entries) item.toJson()],
  };
}

final class Presence {
  const Presence({
    required this.state,
    this.flowId,
    this.step,
    this.flowType,
    this.neuronKind,
    this.traceId,
    this.focus,
    this.reason,
    this.revision = 0,
  });

  final PresenceState state;
  final String? flowId;
  final String? step;
  final String? flowType;
  final String? neuronKind;
  final String? traceId;
  final Focus? focus;
  final String? reason;
  final int revision;

  factory Presence.fromJson(Map<String, dynamic> json) => Presence(
    state: PresenceState.fromWire(_string(json['state'])),
    flowId: _stringOrNull(json['flowId']),
    step: _stringOrNull(json['step']),
    flowType: _stringOrNull(json['flowType']),
    neuronKind: _stringOrNull(json['neuronKind']),
    traceId: _stringOrNull(json['traceId']),
    focus: json['focus'] is Map ? Focus.fromJson(_map(json['focus'])) : null,
    reason: _stringOrNull(json['reason']),
    revision: _int(json['revision']),
  );

  Map<String, Object?> toJson() => {
    'state': state.wire,
    'flowId': flowId,
    'step': step,
    'flowType': flowType,
    'neuronKind': neuronKind,
    'traceId': traceId,
    'focus': focus?.toJson(),
    'reason': reason,
    'revision': revision,
  };
}
