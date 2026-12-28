import 'dart:convert';
import 'dart:ffi';
import 'dart:io';

typedef _AllocNative = Pointer<Uint8> Function(Int32 size);
typedef _AllocDart = Pointer<Uint8> Function(int size);

typedef _FreeNative = Void Function(Pointer<Uint8> ptr, Int32 size);
typedef _FreeDart = void Function(Pointer<Uint8> ptr, int size);

typedef _NodeStartNative = Pointer<Void> Function(
  Pointer<Uint8> seedHex,
  Pointer<Uint8> relayUrl,
);
typedef _NodeStartDart = Pointer<Void> Function(
  Pointer<Uint8> seedHex,
  Pointer<Uint8> relayUrl,
);

typedef _NodeQueryNative = Int32 Function(
  Pointer<Void> node,
  Pointer<Uint8> outBuf,
  Int32 outCap,
);
typedef _NodeQueryDart = int Function(
  Pointer<Void> node,
  Pointer<Uint8> outBuf,
  int outCap,
);

typedef _NodeStopNative = Void Function(Pointer<Void> node);
typedef _NodeStopDart = void Function(Pointer<Void> node);

/// Native `dart:ffi` bridge to the permissive MIT/Apache-2.0 Rust `intochat_net`
/// library (`iroh` QUIC + `iroh-blobs` + `openmls`) on Desktop & Mobile.
final class IntoChatNetBridge {
  IntoChatNetBridge._(DynamicLibrary lib)
    : _alloc = lib.lookupFunction<_AllocNative, _AllocDart>('ic_net_alloc'),
      _free = lib.lookupFunction<_FreeNative, _FreeDart>('ic_net_free'),
      _startNode = lib.lookupFunction<_NodeStartNative, _NodeStartDart>(
        'ic_net_node_start',
      ),
      _nodeId = lib.lookupFunction<_NodeQueryNative, _NodeQueryDart>(
        'ic_net_node_id',
      ),
      _boundAddr = lib.lookupFunction<_NodeQueryNative, _NodeQueryDart>(
        'ic_net_node_bound_addr',
      ),
      _stopNode = lib.lookupFunction<_NodeStopNative, _NodeStopDart>(
        'ic_net_node_stop',
      );

  final _AllocDart _alloc;
  final _FreeDart _free;
  final _NodeStartDart _startNode;
  final _NodeQueryDart _nodeId;
  final _NodeQueryDart _boundAddr;
  final _NodeStopDart _stopNode;

  static bool get isSupported => true;

  static IntoChatNetBridge open({String? libraryPath}) {
    final path = libraryPath ?? defaultLibraryName();
    return IntoChatNetBridge._(DynamicLibrary.open(path));
  }

  static String defaultLibraryName() {
    if (Platform.isWindows) return 'intochat_net.dll';
    if (Platform.isMacOS || Platform.isIOS) return 'libintochat_net.dylib';
    return 'libintochat_net.so';
  }

  int startNode({String ed25519SeedHex = '', String relayUrl = 'loopback'}) {
    final seedPtr = _allocCString(ed25519SeedHex);
    final relayPtr = _allocCString(relayUrl);
    try {
      final handle = _startNode(seedPtr.$1, relayPtr.$1);
      return handle.address;
    } finally {
      _free(seedPtr.$1, seedPtr.$2);
      _free(relayPtr.$1, relayPtr.$2);
    }
  }

  String getNodeId(int handle) => _readQuery(handle, _nodeId);

  String getBoundAddr(int handle) => _readQuery(handle, _boundAddr);

  void stopNode(int handle) {
    if (handle != 0) {
      _stopNode(Pointer<Void>.fromAddress(handle));
    }
  }

  (Pointer<Uint8>, int) _allocCString(String text) {
    final bytes = utf8.encode(text);
    final size = bytes.length + 1;
    final ptr = _alloc(size);
    final list = ptr.asTypedList(size);
    list.setRange(0, bytes.length, bytes);
    list[bytes.length] = 0;
    return (ptr, size);
  }

  String _readQuery(int handle, _NodeQueryDart fn) {
    if (handle == 0) return '';
    const cap = 512;
    final ptr = _alloc(cap);
    try {
      final len = fn(Pointer<Void>.fromAddress(handle), ptr, cap);
      if (len <= 0) return '';
      return utf8.decode(ptr.asTypedList(len));
    } finally {
      _free(ptr, cap);
    }
  }
}
