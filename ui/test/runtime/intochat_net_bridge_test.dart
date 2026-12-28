import 'dart:io';

import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/runtime/transport/intochat_net_bridge.dart';

void main() {
  test('IntoChatNetBridge loads native intochat_net via dart:ffi and derives Ed25519 NodeId', () {
    expect(IntoChatNetBridge.isSupported, isTrue);

    final libName = Platform.isWindows
        ? 'intochat_net.dll'
        : Platform.isMacOS
        ? 'libintochat_net.dylib'
        : 'libintochat_net.so';
    final libPath = '../native/intochat_net/target/release/$libName';
    expect(
      File(libPath).existsSync(),
      isTrue,
      reason: 'Expected compiled native library at $libPath',
    );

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
  });
}
