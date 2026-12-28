/// Web-safe stub for `intochat_net` when `dart:ffi` is unavailable (browser).
final class IntoChatNetBridge {
  IntoChatNetBridge._();

  static bool get isSupported => false;

  static IntoChatNetBridge open({String? libraryPath}) =>
      throw UnsupportedError('intochat_net FFI is not supported on Web.');

  int startNode({String ed25519SeedHex = '', String relayUrl = 'loopback'}) =>
      0;

  String getNodeId(int handle) => '';

  String getBoundAddr(int handle) => '';

  void stopNode(int handle) {}
}
