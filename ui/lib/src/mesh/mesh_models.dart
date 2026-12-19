import 'package:flutter/foundation.dart';

extension type const MeshBrainId(String value) {
  bool get isValid => value.trim().isNotEmpty;

  String get shortLabel =>
      value.length <= 12 ? value : '${value.substring(0, 12)}...';
}

extension type const MeshContentCid(String value) {
  bool get isValid => value.trim().isNotEmpty;

  String get shortCid =>
      value.length <= 16 ? value : '${value.substring(0, 16)}...';
}

enum MeshPairingTransport { qr, mdns, recoverySeed }

@immutable
sealed class MeshSyncEvent {
  const MeshSyncEvent({required this.occurredAtUtc});

  final DateTime occurredAtUtc;
}

@immutable
final class PeerPaired extends MeshSyncEvent {
  const PeerPaired({
    required this.brainId,
    required this.displayName,
    required this.transport,
    required super.occurredAtUtc,
  });

  final MeshBrainId brainId;
  final String displayName;
  final MeshPairingTransport transport;
}

@immutable
final class PackMounted extends MeshSyncEvent {
  const PackMounted({
    required this.cid,
    required this.packName,
    required this.mounted,
    required super.occurredAtUtc,
  });

  final MeshContentCid cid;
  final String packName;
  final bool mounted;
}

@immutable
final class OutboxFlushed extends MeshSyncEvent {
  const OutboxFlushed({
    required this.flushedCount,
    required this.remainingCount,
    required super.occurredAtUtc,
  });

  final int flushedCount;
  final int remainingCount;
}

@immutable
final class MeshPeerSummary {
  const MeshPeerSummary({
    required this.brainId,
    required this.displayName,
    required this.transport,
    required this.isOnline,
    required this.lastSeenUtc,
  });

  final MeshBrainId brainId;
  final String displayName;
  final MeshPairingTransport transport;
  final bool isOnline;
  final DateTime lastSeenUtc;

  MeshPeerSummary copyWith({
    MeshBrainId? brainId,
    String? displayName,
    MeshPairingTransport? transport,
    bool? isOnline,
    DateTime? lastSeenUtc,
  }) => MeshPeerSummary(
    brainId: brainId ?? this.brainId,
    displayName: displayName ?? this.displayName,
    transport: transport ?? this.transport,
    isOnline: isOnline ?? this.isOnline,
    lastSeenUtc: lastSeenUtc ?? this.lastSeenUtc,
  );
}

@immutable
final class KnowledgePackSummary {
  const KnowledgePackSummary({
    required this.cid,
    required this.name,
    required this.eigenTrustScore,
    required this.sizeBytes,
    required this.isMounted,
  });

  final MeshContentCid cid;
  final String name;
  final double eigenTrustScore;
  final int sizeBytes;
  final bool isMounted;

  KnowledgePackSummary copyWith({
    MeshContentCid? cid,
    String? name,
    double? eigenTrustScore,
    int? sizeBytes,
    bool? isMounted,
  }) => KnowledgePackSummary(
    cid: cid ?? this.cid,
    name: name ?? this.name,
    eigenTrustScore: eigenTrustScore ?? this.eigenTrustScore,
    sizeBytes: sizeBytes ?? this.sizeBytes,
    isMounted: isMounted ?? this.isMounted,
  );
}

@immutable
final class OfflineMutationEntry {
  const OfflineMutationEntry({
    required this.mutationId,
    required this.brainId,
    required this.operation,
    required this.payloadJson,
    required this.enqueuedAtUtc,
  });

  final String mutationId;
  final MeshBrainId brainId;
  final String operation;
  final String payloadJson;
  final DateTime enqueuedAtUtc;
}
