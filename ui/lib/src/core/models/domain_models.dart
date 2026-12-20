import '../../generated/wire_models.dart' show OsNotificationItem;

part 'domain_scene_models.dart';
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

  static List<JournalTailSignal> batch(Map<String, dynamic> json) =>
      (json['signals'] as List? ?? [])
          .map((item) => JournalTailSignal.fromJson((item as Map).cast()))
          .toList(growable: false);
}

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

