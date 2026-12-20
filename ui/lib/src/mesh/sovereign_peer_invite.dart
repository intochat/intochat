import 'dart:convert';

import 'package:flutter/foundation.dart';

@immutable
final class SovereignPeerInvite {
  const SovereignPeerInvite({
    required this.brainId,
    required this.displayName,
    required this.peerSigningSpkiBase64,
    required this.wireGuardPublicKeyBase64,
    required this.endpointHints,
    required this.signatureBase64,
  });

  static const schemePrefix = 'intochat://peer/v1?';
  static const defaultCloudUrl = 'https://app.intochat.io';

  final String brainId;
  final String displayName;
  final String peerSigningSpkiBase64;
  final String wireGuardPublicKeyBase64;
  final List<String> endpointHints;
  final String signatureBase64;

  Uri? resolvePrimaryUiBaseUri() {
    for (final rawHint in endpointHints) {
      final hint = rawHint.trim();
      if (hint.isEmpty || hint.toLowerCase().startsWith('wg://')) continue;
      if (hint.startsWith('https://') || hint.startsWith('http://')) {
        final uri = Uri.tryParse(hint);
        if (uri != null && uri.host.isNotEmpty) {
          return _normalizeEdgeUri(uri);
        }
      } else {
        final candidate = Uri.tryParse('https://$hint');
        if (candidate != null && candidate.host.isNotEmpty) {
          return _normalizeEdgeUri(candidate);
        }
      }
    }
    return null;
  }

  static Uri _normalizeEdgeUri(Uri uri) {
    if (uri.path.isEmpty || uri.path == '/') {
      return uri.replace(path: '/');
    }
    return uri;
  }

  static SovereignPeerInvite? tryParse(String raw) {
    final trimmed = raw.trim();
    if (!trimmed.startsWith(schemePrefix)) return null;
    final payload = trimmed.substring(schemePrefix.length).trim();
    if (payload.isEmpty || payload.length > 16384) return null;
    try {
      final normalized = base64Url.normalize(payload);
      final decodedBytes = base64Url.decode(normalized);
      final json = jsonDecode(utf8.decode(decodedBytes));
      if (json is! Map<String, dynamic>) return null;
      final brainId = (json['brainId'] ?? '').toString().trim();
      final spki = (json['peerSigningSpkiBase64'] ?? '').toString().trim();
      final wgPub = (json['wireGuardCurve25519PublicKeyBase64'] ?? '')
          .toString()
          .trim();
      final sig = (json['signatureBase64'] ?? '').toString().trim();
      if (brainId.isEmpty || spki.isEmpty || wgPub.isEmpty || sig.isEmpty) {
        return null;
      }
      final displayName = (json['displayName'] ?? brainId).toString().trim();
      final rawHints = json['endpointHints'];
      final hints = rawHints is List
          ? rawHints
                .map((e) => e.toString().trim())
                .where((e) => e.isNotEmpty)
                .toList(growable: false)
          : const <String>[];
      return SovereignPeerInvite(
        brainId: brainId,
        displayName: displayName.isEmpty ? brainId : displayName,
        peerSigningSpkiBase64: spki,
        wireGuardPublicKeyBase64: wgPub,
        endpointHints: hints,
        signatureBase64: sig,
      );
    } catch (_) {
      return null;
    }
  }
}
