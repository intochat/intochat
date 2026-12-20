import 'dart:async';
import 'dart:convert';
import 'dart:io';

import 'lan_beacon_scanner.dart';

Future<List<DiscoveredLanBrain>> scanLanMeshBeacons({
  int udpPort = 41973,
  Duration listenFor = const Duration(milliseconds: 1200),
}) async {
  final found = <String, DiscoveredLanBrain>{};
  RawDatagramSocket? socket;
  StreamSubscription<RawSocketEvent>? sub;
  try {
    socket = await RawDatagramSocket.bind(
      InternetAddress.anyIPv4,
      udpPort,
      reuseAddress: true,
    );
    sub = socket.listen((event) {
      if (event != RawSocketEvent.read) return;
      final dg = socket?.receive();
      if (dg == null || dg.data.isEmpty) return;
      final parsed = parseLanBeaconPayload(
        dg.data,
        senderAddress: dg.address.address,
      );
      if (parsed != null) {
        found[parsed.brainId] = parsed;
      }
    });
    await Future<void>.delayed(listenFor);
  } catch (_) {
    return const <DiscoveredLanBrain>[];
  } finally {
    await sub?.cancel();
    socket?.close();
  }
  final list = found.values.toList()
    ..sort((a, b) => a.hostName.compareTo(b.hostName));
  return list;
}

DiscoveredLanBrain? parseLanBeaconPayload(
  List<int> utf8Bytes, {
  required String senderAddress,
}) {
  try {
    final decoded = jsonDecode(utf8.decode(utf8Bytes, allowMalformed: false));
    if (decoded is! Map<String, dynamic>) return null;
    final brainId = (decoded['BrainId'] ?? decoded['brainId'] ?? '')
        .toString()
        .trim();
    if (brainId.isEmpty) return null;
    final sig = decoded['Signature'] ?? decoded['signature'];
    final spki =
        decoded['SignerPublicKeySpki'] ?? decoded['signerPublicKeySpki'];
    if (sig == null || spki == null) return null;
    final hostName =
        (decoded['HostName'] ?? decoded['hostName'] ?? senderAddress)
            .toString()
            .trim();
    final rawPort = decoded['MeshPort'] ?? decoded['meshPort'];
    final meshPort = rawPort is int
        ? rawPort
        : int.tryParse('$rawPort') ?? 7443;
    return DiscoveredLanBrain(
      brainId: brainId,
      hostName: hostName.isEmpty ? senderAddress : hostName,
      address: senderAddress,
      meshPort: meshPort > 0 ? meshPort : 7443,
      observedAtUtc: DateTime.now().toUtc(),
    );
  } catch (_) {
    return null;
  }
}
