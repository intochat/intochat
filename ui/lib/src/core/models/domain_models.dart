import '../../generated/wire_models.dart' show OsNotificationItem;

// --- src/core/models/installed_app.dart ---
class InstalledAppSummary {
  const InstalledAppSummary({
    required this.id,
    required this.title,
    required this.description,
    required this.status,
    required this.version,
    required this.operations,
    this.icon,
    this.publishedVersion,
    this.edited = false,
    this.updateAvailable = false,
  });
  final String id, title, description, status, version;
  final List<String> operations;
  final String? icon, publishedVersion;
  final bool edited, updateAvailable;
  factory InstalledAppSummary.fromJson(Map<String, dynamic> json) =>
      InstalledAppSummary(
        id: json['name'] as String,
        title: json['title'] as String? ?? json['name'] as String,
        description: json['description'] as String? ?? '',
        status: json['status'] as String? ?? '',
        version: json['version'] as String? ?? '',
        operations: [
          for (final operation in json['operations'] as List? ?? const [])
            operation as String,
        ],
        icon: json['icon'] as String?,
        publishedVersion: json['publishedVersion'] as String?,
        edited: json['edited'] == true,
        updateAvailable: json['updateAvailable'] == true,
      );
}

// --- src/core/models/compute_usage.dart ---
class EnclaveAttestationProof {
  const EnclaveAttestationProof({
    required this.activeExecutionTier,
    required this.cpuTeeKind,
    required this.gpuTeeKind,
    required this.dmVerityRootHash,
    required this.launchMeasurementHex,
    required this.verifiedAtUtc,
    required this.rawQuoteJson,
  });

  final String activeExecutionTier;
  final String cpuTeeKind;
  final String gpuTeeKind;
  final String dmVerityRootHash;
  final String launchMeasurementHex;
  final String verifiedAtUtc;
  final String rawQuoteJson;

  factory EnclaveAttestationProof.fromJson(Map<String, dynamic> json) =>
      EnclaveAttestationProof(
        activeExecutionTier:
            json['activeExecutionTier'] as String? ??
            'Attested Confidential TEE',
        cpuTeeKind: json['cpuTeeKind'] as String? ?? '',
        gpuTeeKind: json['gpuTeeKind'] as String? ?? '',
        dmVerityRootHash: json['dmVerityRootHash'] as String? ?? '',
        launchMeasurementHex: json['launchMeasurementHex'] as String? ?? '',
        verifiedAtUtc: json['verifiedAtUtc'] as String? ?? '',
        rawQuoteJson: json['rawQuoteJson'] as String? ?? '{}',
      );
}

class ComputeSummary {
  const ComputeSummary({
    required this.balanceMicros,
    required this.spentMicros,
    this.rows = const [],
    this.knownListPriceMicros,
    this.unpricedCount,
    this.pendingCount,
    this.unknownCount,
    this.enclaveAttestation,
  });
  final int balanceMicros, spentMicros;
  final List<ComputeRow> rows;
  final int? knownListPriceMicros, unpricedCount, pendingCount, unknownCount;
  final EnclaveAttestationProof? enclaveAttestation;
  factory ComputeSummary.fromJson(Map<String, dynamic> json) => ComputeSummary(
    balanceMicros: (json['balanceMicros'] as num?)?.toInt() ?? 0,
    spentMicros: (json['spentMicros'] as num?)?.toInt() ?? 0,
    knownListPriceMicros: (json['knownListPriceMicros'] as num?)?.toInt(),
    unpricedCount: (json['unpricedCount'] as num?)?.toInt(),
    pendingCount: (json['pendingCount'] as num?)?.toInt(),
    unknownCount: (json['unknownCount'] as num?)?.toInt(),
    enclaveAttestation: json['enclaveAttestation'] is Map
        ? EnclaveAttestationProof.fromJson(
            Map<String, dynamic>.from(json['enclaveAttestation'] as Map),
          )
        : null,
    rows: [
      for (final row in json['rows'] as List? ?? const [])
        ComputeRow.fromJson(Map<String, dynamic>.from(row as Map)),
    ],
  );
}

class ComputeRow {
  const ComputeRow({
    required this.key,
    required this.micros,
    this.count = 0,
    this.knownListPriceMicros,
    this.unpricedCount,
    this.pendingCount,
    this.unknownCount,
  });
  final String key;
  final int micros, count;
  final int? knownListPriceMicros, unpricedCount, pendingCount, unknownCount;
  factory ComputeRow.fromJson(Map<String, dynamic> json) => ComputeRow(
    key: json['key'] as String,
    micros: (json['micros'] as num?)?.toInt() ?? 0,
    count: (json['count'] as num?)?.toInt() ?? 0,
    knownListPriceMicros: (json['knownListPriceMicros'] as num?)?.toInt(),
    unpricedCount: (json['unpricedCount'] as num?)?.toInt(),
    pendingCount: (json['pendingCount'] as num?)?.toInt(),
    unknownCount: (json['unknownCount'] as num?)?.toInt(),
  );
}

// --- src/core/models/journal_models.dart ---
final class JournaledSignalView {
  const JournaledSignalView({
    required this.sequence,
    required this.type,
    required this.publisher,
    required this.payload,
    required this.at,
    this.traceId,
    this.causationId,
    this.alias,
  });
  final int sequence;
  final String type;
  final String publisher;
  final Map<String, dynamic> payload;
  final String at;
  final String? traceId;
  final String? causationId;

  /// The journal alias of the signal ([type] is the payload's record name); null when the source does not say.
  final String? alias;

  factory JournaledSignalView.fromJson(Map<String, dynamic> json) =>
      JournaledSignalView(
        sequence: (json['sequence'] as num).toInt(),
        type: json['type'] as String,
        publisher: json['publisher'] as String,
        payload: (json['payload'] as Map).cast<String, dynamic>(),
        at: json['at'] as String,
        traceId: json['traceId'] as String?,
        causationId: json['causationId'] as String?,
        alias: json['alias'] as String?,
      );

  Map<String, dynamic> toJson() => {
    'sequence': sequence,
    'type': type,
    'publisher': publisher,
    'payload': payload,
    'at': at,
    'traceId': traceId,
    'causationId': causationId,
    if (alias != null) 'alias': alias,
  };
}

/// One signal of the journal tail (`GET /brains/{id}/journal/tail`): who published it under which alias, never the payload.
final class JournalTailSignal {
  const JournalTailSignal({
    required this.seq,
    required this.publisher,
    required this.alias,
    required this.at,
    this.traceId,
    this.causationId,
  });
  final int seq;
  final String publisher, alias;
  final DateTime at;
  final String? traceId, causationId;

  factory JournalTailSignal.fromJson(Map<String, dynamic> json) =>
      JournalTailSignal(
        seq: (json['seq'] as num).toInt(),
        publisher: json['publisher'] as String,
        alias: json['alias'] as String,
        at: DateTime.parse(json['at'] as String),
        traceId: json['traceId'] as String?,
        causationId: json['causationId'] as String?,
      );

  /// The signals of one `journaled-signal` event's data, `{"signals":[...]}`.
  static List<JournalTailSignal> batch(Map<String, dynamic> json) =>
      (json['signals'] as List? ?? [])
          .map((item) => JournalTailSignal.fromJson((item as Map).cast()))
          .toList(growable: false);
}

// --- src/core/models/notification_models.dart ---
final class OsNotificationList {
  const OsNotificationList({required this.items, required this.unreadCount});

  final List<OsNotificationItem> items;
  final int unreadCount;

  factory OsNotificationList.fromJson(Map<String, dynamic> json) {
    final rawItems = json['items'];
    final items = rawItems is List
        ? [
            for (final item in rawItems)
              if (item is Map)
                OsNotificationItem.fromJson(Map<String, dynamic>.from(item)),
          ]
        : const <OsNotificationItem>[];
    final unreadRaw = json['unreadCount'];
    final unreadCount = unreadRaw is int
        ? unreadRaw
        : items.where((item) => !item.read).length;
    return OsNotificationList(items: items, unreadCount: unreadCount);
  }
}

// --- src/core/models/scene_models.dart ---
List<Map<String, dynamic>> _objects(Object? value) =>
    (value as List<Object?>? ?? const [])
        .whereType<Map<Object?, Object?>>()
        .map((e) => e.cast<String, dynamic>())
        .toList(growable: false);

Map<String, String> _strings(Object? value) =>
    (value as Map? ?? const {}).map((key, value) => MapEntry('$key', '$value'));

Map<String, dynamic>? _object(Object? value) =>
    value is Map ? value.cast<String, dynamic>() : null;

double _number(Object? value, double fallback) =>
    (value as num?)?.toDouble() ?? fallback;

final class SceneTransform {
  const SceneTransform({
    this.x = 0,
    this.y = 0,
    this.z = 0,
    this.scale = 1,
    this.rotation = 0,
    this.opacity = 1,
  });
  final double x, y, z, scale, rotation, opacity;

  factory SceneTransform.fromJson(Map<String, dynamic> json) => SceneTransform(
    x: _number(json['x'], 0),
    y: _number(json['y'], 0),
    z: _number(json['z'], 0),
    scale: _number(json['scale'], 1),
    rotation: _number(json['rotation'], 0),
    opacity: _number(json['opacity'], 1),
  );
}

final class SceneTween {
  const SceneTween({
    required this.property,
    required this.from,
    required this.to,
    required this.milliseconds,
    this.curve = 'easeInOut',
    this.repeat = false,
  });
  final String property, curve;
  final double from, to;
  final int milliseconds;
  final bool repeat;

  factory SceneTween.fromJson(Map<String, dynamic> json) => SceneTween(
    property: json['property'] as String,
    from: _number(json['from'], 0),
    to: _number(json['to'], 0),
    milliseconds: (json['milliseconds'] as num?)?.toInt() ?? 0,
    curve: json['curve'] as String? ?? 'easeInOut',
    repeat: json['repeat'] == true,
  );
}

final class SceneNode {
  const SceneNode({
    required this.id,
    required this.type,
    this.transform = const SceneTransform(),
    this.style,
    this.parameters = const {},
    this.children = const [],
    this.tweens = const [],
    this.inputs = const [],
    this.tree,
  });
  final String id, type;
  final SceneTransform transform;
  final String? style;
  final Map<String, String> parameters;
  final List<SceneNode> children;
  final List<SceneTween> tweens;
  final List<String> inputs;
  final BehaviorTreeDef? tree;

  factory SceneNode.fromJson(Map<String, dynamic> json) {
    final transform = _object(json['transform']);
    final tree = _object(json['tree']);
    return SceneNode(
      id: json['id'] as String,
      type: json['type'] as String,
      transform: transform == null
          ? const SceneTransform()
          : SceneTransform.fromJson(transform),
      style: json['style'] as String?,
      parameters: _strings(json['parameters']),
      children: _objects(json['children'])
          .map(SceneNode.fromJson)
          .toList(growable: false),
      tweens: _objects(json['tweens'])
          .map(SceneTween.fromJson)
          .toList(growable: false),
      inputs: (json['inputs'] as List? ?? const [])
          .map((e) => '$e')
          .toList(growable: false),
      tree: tree == null ? null : BehaviorTreeDef.fromJson(tree),
    );
  }
}

final class SceneCamera {
  const SceneCamera({this.x = 0, this.y = 0, this.zoom = 1});
  final double x, y, zoom;

  factory SceneCamera.fromJson(Map<String, dynamic> json) => SceneCamera(
    x: _number(json['x'], 0),
    y: _number(json['y'], 0),
    zoom: _number(json['zoom'], 1),
  );
}

final class SceneDefinition {
  const SceneDefinition({
    this.nodes = const [],
    this.camera = const SceneCamera(),
    this.background = '#0B0F14',
  });
  final List<SceneNode> nodes;
  final SceneCamera camera;
  final String background;

  factory SceneDefinition.fromJson(Map<String, dynamic> json) {
    final camera = _object(json['camera']);
    return SceneDefinition(
      nodes: _objects(json['nodes'])
          .map(SceneNode.fromJson)
          .toList(growable: false),
      camera: camera == null
          ? const SceneCamera()
          : SceneCamera.fromJson(camera),
      background: json['background'] as String? ?? '#0B0F14',
    );
  }
}

final class SceneState {
  const SceneState({
    required this.name,
    required this.revision,
    required this.definition,
  });
  final String name;
  final int revision;
  final SceneDefinition definition;

  factory SceneState.fromJson(Map<String, dynamic> json) {
    final definition = _object(json['definition']);
    return SceneState(
      name: json['name'] as String? ?? '',
      revision: (json['revision'] as num?)?.toInt() ?? 0,
      definition: definition == null
          ? const SceneDefinition()
          : SceneDefinition.fromJson(definition),
    );
  }
}

// --- src/core/models/table_models.dart ---
final class TableRequestException implements Exception {
  const TableRequestException(this.statusCode, this.message);
  final int statusCode;
  final String message;
  @override
  String toString() => 'Table request failed ($statusCode): $message';
}

// --- src/core/models/tree_models.dart ---
final class TreeNode {
  const TreeNode({
    required this.kind,
    this.children = const [],
    this.key,
    this.value,
    this.seconds = 0,
    this.x = 0,
    this.y = 0,
    this.factor = 1,
    this.alpha = 1,
    this.amplitude = 0,
    this.memory = false,
  });

  final String kind;
  final List<TreeNode> children;
  final String? key, value;
  final double seconds, x, y, factor, alpha, amplitude;
  final bool memory;

  factory TreeNode.fromJson(Map<String, dynamic> json) => TreeNode(
    kind: json['kind'] as String,
    children: (json['children'] as List<Object?>? ?? const [])
        .whereType<Map<Object?, Object?>>()
        .map((e) => TreeNode.fromJson(e.cast<String, dynamic>()))
        .toList(growable: false),
    key: json['key'] as String?,
    value: json['value'] as String?,
    seconds: _number(json['seconds'], 0),
    x: _number(json['x'], 0),
    y: _number(json['y'], 0),
    factor: _number(json['factor'], 1),
    alpha: _number(json['alpha'], 1),
    amplitude: _number(json['amplitude'], 0),
    memory: json['memory'] == true,
  );

  Map<String, Object?> toJson() => {
    'kind': kind,
    'children': children.map((c) => c.toJson()).toList(growable: false),
    'key': key,
    'value': value,
    'seconds': seconds,
    'x': x,
    'y': y,
    'factor': factor,
    'alpha': alpha,
    'amplitude': amplitude,
    'memory': memory,
  };
}

final class BehaviorTreeDef {
  const BehaviorTreeDef(this.root);
  final TreeNode root;

  factory BehaviorTreeDef.fromJson(Map<String, dynamic> json) =>
      BehaviorTreeDef(
        TreeNode.fromJson((json['root'] as Map).cast<String, dynamic>()),
      );

  Map<String, Object?> toJson() => {'root': root.toJson()};
}
