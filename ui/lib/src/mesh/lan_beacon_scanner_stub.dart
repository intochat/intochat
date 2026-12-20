import 'lan_beacon_scanner.dart';

Future<List<DiscoveredLanBrain>> scanLanMeshBeacons({
  int udpPort = 41973,
  Duration listenFor = const Duration(milliseconds: 1200),
}) async => const <DiscoveredLanBrain>[];
