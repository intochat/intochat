import 'package:flutter/foundation.dart';

import 'lan_beacon_scanner_stub.dart'
    if (dart.library.io) 'lan_beacon_scanner_io.dart'
    as impl;

@immutable
final class DiscoveredLanBrain {
  const DiscoveredLanBrain({
    required this.brainId,
    required this.hostName,
    required this.address,
    required this.meshPort,
    required this.observedAtUtc,
  });

  final String brainId;
  final String hostName;
  final String address;
  final int meshPort;
  final DateTime observedAtUtc;

  Uri toHttpKernelUri({int defaultHttpPort = 5080}) =>
      Uri(scheme: 'http', host: address, port: defaultHttpPort);

  Uri toMeshEdgeUri() => Uri(
    scheme: 'https',
    host: address,
    port: meshPort,
    path: '/mesh/v1/edge/',
  );
}

Future<List<DiscoveredLanBrain>> scanLanMeshBeacons({
  int udpPort = 41973,
  Duration listenFor = const Duration(milliseconds: 1200),
}) => impl.scanLanMeshBeacons(udpPort: udpPort, listenFor: listenFor);
