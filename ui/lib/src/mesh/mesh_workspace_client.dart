import 'dart:convert';

import 'package:http/http.dart' as http;

import 'mesh_models.dart';

final class MeshWorkspaceClient {
  MeshWorkspaceClient({required String apiBaseUrl, http.Client? httpClient})
    : _baseUri = Uri.parse(apiBaseUrl),
      _http = httpClient ?? http.Client(),
      _ownsClient = httpClient == null;

  final Uri _baseUri;
  final http.Client _http;
  final bool _ownsClient;

  Uri _endpoint(String path, [Map<String, String>? query]) =>
      _baseUri.resolve(path).replace(queryParameters: query);

  Future<List<MeshPeerSummary>> fetchLanPeers() async {
    final response = await _http.get(_endpoint('/api/mesh/lan-peers'));
    if (response.statusCode < 200 || response.statusCode >= 300) {
      return const <MeshPeerSummary>[];
    }
    return _decodeList(response.body, 'peers').map(_parsePeer).toList();
  }

  Future<bool> pairPeer({
    required String pairingCode,
    required MeshPairingTransport transport,
  }) async {
    final response = await _http.post(
      _endpoint('/api/mesh/peers/pair'),
      headers: const <String, String>{'content-type': 'application/json'},
      body: jsonEncode(<String, Object?>{
        'pairingCode': pairingCode,
        'transport': transport.name,
      }),
    );
    return response.statusCode >= 200 && response.statusCode < 300;
  }

  Future<List<KnowledgePackSummary>> searchKnowledgePacks({
    String query = '',
  }) async {
    final params = query.trim().isEmpty
        ? null
        : <String, String>{'q': query.trim()};
    final response = await _http.get(
      _endpoint('/api/mesh/skills/search', params),
    );
    if (response.statusCode < 200 || response.statusCode >= 300) {
      return const <KnowledgePackSummary>[];
    }
    return _decodeList(response.body, 'packs').map(_parsePack).toList();
  }

  Future<bool> setPackMounted({
    required MeshContentCid cid,
    required bool mount,
  }) async {
    final response = await _http.post(
      _endpoint('/api/mesh/skills/install'),
      headers: const <String, String>{'content-type': 'application/json'},
      body: jsonEncode(<String, Object?>{'cid': cid.value, 'mount': mount}),
    );
    return response.statusCode >= 200 && response.statusCode < 300;
  }

  Future<List<OfflineMutationEntry>> fetchOutbox() async {
    final response = await _http.get(_endpoint('/api/mesh/outbox'));
    if (response.statusCode < 200 || response.statusCode >= 300) {
      return const <OfflineMutationEntry>[];
    }
    return _decodeList(response.body, 'entries').map(_parseOutbox).toList();
  }

  Future<bool> retryOutboxMutation(OfflineMutationEntry entry) async {
    final response = await _http.post(
      _endpoint('/api/mesh/outbox/retry'),
      headers: const <String, String>{'content-type': 'application/json'},
      body: jsonEncode(<String, Object?>{
        'mutationId': entry.mutationId,
        'brainId': entry.brainId.value,
        'operation': entry.operation,
        'payloadJson': entry.payloadJson,
      }),
    );
    return response.statusCode >= 200 && response.statusCode < 300;
  }

  void dispose() {
    if (_ownsClient) {
      _http.close();
    }
  }

  List<Map<String, dynamic>> _decodeList(String body, String key) {
    final decoded = jsonDecode(body);
    final pascalKey = key.isEmpty
        ? key
        : '${key[0].toUpperCase()}${key.substring(1)}';
    final raw = decoded is List
        ? decoded
        : (decoded is Map<String, dynamic>
              ? (decoded[key] ?? decoded[pascalKey])
              : null);
    if (raw is! List) return const <Map<String, dynamic>>[];
    return raw.whereType<Map<String, dynamic>>().toList(growable: false);
  }

  MeshPeerSummary _parsePeer(Map<String, dynamic> json) => MeshPeerSummary(
    brainId: MeshBrainId((json['brainId'] ?? json['BrainId'] ?? '').toString()),
    displayName:
        (json['displayName'] ??
                json['DisplayName'] ??
                json['brainId'] ??
                json['BrainId'] ??
                'Peer')
            .toString(),
    transport: _parseTransport(
      (json['transport'] ?? json['Transport'] ?? 'mdns').toString(),
    ),
    isOnline: (json['isOnline'] ?? json['IsOnline']) != false,
    lastSeenUtc:
        DateTime.tryParse(
          (json['lastSeenUtc'] ?? json['LastSeenUtc'] ?? '').toString(),
        ) ??
        DateTime.now().toUtc(),
  );

  MeshPairingTransport _parseTransport(String raw) =>
      switch (raw.toLowerCase()) {
        'qr' => MeshPairingTransport.qr,
        'recoveryseed' || 'recovery_seed' => MeshPairingTransport.recoverySeed,
        _ => MeshPairingTransport.mdns,
      };

  KnowledgePackSummary _parsePack(Map<String, dynamic> json) =>
      KnowledgePackSummary(
        cid: MeshContentCid((json['cid'] ?? json['id'] ?? '').toString()),
        name: (json['name'] ?? json['title'] ?? 'Knowledge Pack').toString(),
        eigenTrustScore: _asDouble(
          json['eigenTrustScore'] ?? json['trustScore'],
        ),
        sizeBytes: _asInt(json['sizeBytes']),
        isMounted: json['isMounted'] == true || json['installed'] == true,
      );

  OfflineMutationEntry _parseOutbox(Map<String, dynamic> json) =>
      OfflineMutationEntry(
        mutationId: (json['mutationId'] ?? json['id'] ?? '').toString(),
        brainId: MeshBrainId((json['brainId'] ?? '').toString()),
        operation: (json['operation'] ?? 'sync').toString(),
        payloadJson: (json['payloadJson'] ?? '{}').toString(),
        enqueuedAtUtc:
            DateTime.tryParse((json['enqueuedAtUtc'] ?? '').toString()) ??
            DateTime.now().toUtc(),
      );

  double _asDouble(Object? value) =>
      value is num ? value.toDouble() : double.tryParse('$value') ?? 0.5;

  int _asInt(Object? value) =>
      value is num ? value.toInt() : int.tryParse('$value') ?? 0;
}
