import 'dart:io';

import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/runtime/transport/intochat_net_bridge.dart';

String _resolveNativeLibPath() {
  final envPath = Platform.environment['INTOCHAT_NET_LIB_PATH']?.trim();
  if (envPath != null && envPath.isNotEmpty) return envPath;

  final libName = Platform.isWindows
      ? 'intochat_net.dll'
      : Platform.isMacOS
      ? 'libintochat_net.dylib'
      : 'libintochat_net.so';
  return '../native/intochat_net/target/release/$libName';
}

void main() {
  final libPath = _resolveNativeLibPath();
  final hasNativeLib = File(libPath).existsSync();

  test(
    'IntoChatNetBridge loads native intochat_net via dart:ffi and derives Ed25519 NodeId',
    tags: const ['integration'],
    skip: hasNativeLib
        ? false
        : 'Native intochat_net library not found at $libPath (set INTOCHAT_NET_LIB_PATH or build native/intochat_net)',
    () {
      expect(IntoChatNetBridge.isSupported, isTrue);

      final bridge = IntoChatNetBridge.open(libraryPath: libPath);
      final handle = bridge.startNode(
        ed25519SeedHex:
            '5555555555555555555555555555555555555555555555555555555555555555',
        relayUrl: 'loopback',
      );
      expect(handle, isNot(0));
      try {
        final nodeId = bridge.getNodeId(handle);
        final boundAddr = bridge.getBoundAddr(handle);
        expect(nodeId.length, 64);
        expect(boundAddr, startsWith(nodeId));
      } finally {
        bridge.stopNode(handle);
      }
    },
  );
}
