import 'dart:async';
import 'dart:convert';
import 'dart:io';
import 'dart:typed_data';

import 'package:grpc/grpc.dart';
import 'package:grpc/grpc_connection_interface.dart';

/// Derives the dedicated HTTP/2 cleartext (`h2c` prior-knowledge) Unix socket
/// path (`neurons.h2c.sock`) from an owner socket path (`neurons.sock`),
/// matching `KernelHost.DeriveNativeGrpcSocketPath`.
String _deriveH2cSocketPath(String ownerSocketPath) {
  final lastSlash = ownerSocketPath.lastIndexOf(RegExp(r'[/\\]'));
  final lastDot = ownerSocketPath.lastIndexOf('.');
  if (lastDot > lastSlash) {
    return '${ownerSocketPath.substring(0, lastDot)}.h2c${ownerSocketPath.substring(lastDot)}';
  }
  return '$ownerSocketPath.h2c';
}

/// Creates a gRPC channel to the kernel on desktop/mobile (`dart:io`).
///
/// - For `unix://`, uses native HTTP/2 [ClientChannel] with cleartext `h2c`
///   against the dedicated `.h2c.sock` when present (falling back to the
///   configured socket path).
/// - For `https://`, uses native HTTP/2 [ClientChannel] with TLS.
/// - For plaintext `http://`, uses gRPC-Web over HTTP/1.1 (`application/grpc-web+proto`),
///   because local Kestrel/Aspire proxies reject HTTP/2 cleartext (`h2c`) with
///   `HTTP_1_1_REQUIRED` while Kestrel's gRPC-Web middleware handles both unary
///   and server-streaming RPCs over HTTP/1.1.
ClientChannelBase createNeuronChannel(Uri baseUri) {
  if (baseUri.scheme == 'unix') {
    final socketPath = Uri.decodeComponent(baseUri.path);
    final h2cPath = _deriveH2cSocketPath(socketPath);
    final targetPath = File(h2cPath).existsSync() ? h2cPath : socketPath;
    return ClientChannel(
      InternetAddress(targetPath, type: InternetAddressType.unix),
      port: 0,
      options: const ChannelOptions(credentials: ChannelCredentials.insecure()),
    );
  }
  if (baseUri.scheme == 'https') {
    return ClientChannel(
      baseUri.host,
      port: baseUri.hasPort ? baseUri.port : 443,
      options: const ChannelOptions(
        credentials: ChannelCredentials.secure(),
        idleTimeout: Duration(minutes: 4),
        connectionTimeout: Duration(seconds: 10),
      ),
    );
  }
  return _Http1GrpcWebClientChannel(baseUri);
}

CallOptions platformCallOptions() => CallOptions();

final class _Http1GrpcWebClientChannel extends ClientChannelBase {
  _Http1GrpcWebClientChannel(this.uri);

  final Uri uri;

  @override
  ClientConnection createConnection() => _Http1GrpcWebClientConnection(uri);
}

final class _Http1GrpcWebClientConnection implements ClientConnection {
  _Http1GrpcWebClientConnection(this.uri);

  final Uri uri;
  final HttpClient _httpClient = HttpClient();
  final Set<_Http1GrpcWebTransportStream> _activeStreams = {};

  @override
  String get authority => uri.authority;

  @override
  String get scheme => uri.scheme;

  @override
  void dispatchCall(ClientCall<dynamic, dynamic> call) {
    call.onConnectionReady(this);
  }

  @override
  GrpcTransportStream makeRequest(
    String path,
    Duration? timeout,
    Map<String, String> metadata,
    ErrorHandler onRequestFailure, {
    required CallOptions callOptions,
  }) {
    final requestUri = uri.resolve(path);
    late final _Http1GrpcWebTransportStream stream;
    stream = _Http1GrpcWebTransportStream(
      _httpClient,
      requestUri,
      timeout,
      Map<String, String>.from(metadata),
      onRequestFailure,
      () => _activeStreams.remove(stream),
    );
    _activeStreams.add(stream);
    return stream;
  }

  @override
  Future<void> shutdown() async {
    _httpClient.close(force: false);
  }

  @override
  Future<void> terminate() async {
    for (final stream in List.of(_activeStreams)) {
      await stream.terminate();
    }
    _activeStreams.clear();
    _httpClient.close(force: true);
  }

  @override
  set onStateChanged(void Function(ConnectionState) cb) {
    // HTTP/1.1 gRPC-Web is stateless per request; no persistent socket state.
  }
}

final class _Http1GrpcWebTransportStream implements GrpcTransportStream {
  _Http1GrpcWebTransportStream(
    this._httpClient,
    this._requestUri,
    this._timeout,
    this._metadata,
    this._onError,
    this._onDone,
  ) {
    _outgoingMessages.stream.listen(
      (data) => _requestFrames.add(frame(data)),
      onDone: () => unawaited(_sendRequest()),
      onError: (Object error, StackTrace stackTrace) {
        _fail(error, stackTrace);
      },
      cancelOnError: true,
    );
  }

  final HttpClient _httpClient;
  final Uri _requestUri;
  final Duration? _timeout;
  final Map<String, String> _metadata;
  final ErrorHandler _onError;
  final void Function() _onDone;

  final StreamController<GrpcMessage> _incomingMessages = StreamController();
  final StreamController<List<int>> _outgoingMessages = StreamController();
  final List<List<int>> _requestFrames = [];
  final _GrpcWebFrameParser _parser = _GrpcWebFrameParser();

  HttpClientRequest? _httpRequest;
  StreamSubscription<List<int>>? _responseSub;
  bool _terminated = false;
  bool _finished = false;

  @override
  Stream<GrpcMessage> get incomingMessages => _incomingMessages.stream;

  @override
  StreamSink<List<int>> get outgoingMessages => _outgoingMessages.sink;

  Future<void> _sendRequest() async {
    if (_terminated) return;
    try {
      final req = await _httpClient.postUrl(_requestUri);
      if (_terminated) {
        req.abort();
        return;
      }
      _httpRequest = req;

      var hasContentType = false;
      var hasGrpcTimeout = false;
      for (final entry in _metadata.entries) {
        final lower = entry.key.toLowerCase();
        if (lower.startsWith(':') ||
            lower == 'host' ||
            lower == 'content-length') {
          continue;
        }
        if (lower == 'content-type') hasContentType = true;
        if (lower == 'grpc-timeout') hasGrpcTimeout = true;
        req.headers.set(entry.key, entry.value);
      }

      if (!hasContentType) {
        req.headers.set('content-type', 'application/grpc-web+proto');
      }
      req.headers.set('accept', 'application/grpc-web+proto');
      req.headers.set('x-grpc-web', '1');
      if (_timeout != null && !hasGrpcTimeout) {
        req.headers.set('grpc-timeout', toTimeoutString(_timeout));
      }

      for (final framed in _requestFrames) {
        req.add(framed);
      }

      final response = await req.close();
      if (_terminated) {
        unawaited(response.drain<void>().catchError((_) {}));
        return;
      }

      if (response.statusCode != HttpStatus.ok) {
        final body = await response
            .transform(utf8.decoder)
            .join()
            .catchError((_) => '');
        _fail(
          GrpcError.unavailable(
            'HTTP ${response.statusCode} from gRPC-Web endpoint ${_requestUri.path}',
            null,
            body.isEmpty ? null : body,
          ),
          StackTrace.current,
        );
        return;
      }

      final responseHeaders = <String, String>{};
      response.headers.forEach((name, values) {
        responseHeaders[name.toLowerCase()] = values.join(', ');
      });
      if (!_incomingMessages.isClosed) {
        _incomingMessages.add(GrpcMetadata(responseHeaders));
      }

      _responseSub = response.listen(
        (chunk) {
          if (_terminated || _incomingMessages.isClosed) return;
          try {
            final messages = _parser.addChunk(chunk);
            for (final msg in messages) {
              if (_terminated || _incomingMessages.isClosed) break;
              _incomingMessages.add(msg);
            }
          } catch (e, st) {
            _fail(e, st);
          }
        },
        onError: (Object error, StackTrace stackTrace) {
          if (_terminated) return;
          _fail(
            error is GrpcError
                ? error
                : GrpcError.unavailable('gRPC-Web stream error: $error'),
            stackTrace,
          );
        },
        onDone: _finish,
        cancelOnError: true,
      );
    } catch (e, st) {
      if (_terminated) return;
      _fail(
        e is GrpcError
            ? e
            : GrpcError.unavailable('gRPC-Web connection error: $e'),
        st,
      );
    }
  }

  void _fail(Object error, StackTrace stackTrace) {
    if (_finished) return;
    _onError(error, stackTrace);
    _finish();
  }

  void _finish() {
    if (_finished) return;
    _finished = true;
    if (!_incomingMessages.isClosed) {
      unawaited(_incomingMessages.close());
    }
    if (!_outgoingMessages.isClosed) {
      unawaited(_outgoingMessages.close());
    }
    _onDone();
  }

  @override
  Future<void> terminate() async {
    if (_terminated) return;
    _terminated = true;
    final sub = _responseSub;
    _responseSub = null;
    if (sub != null) {
      await sub.cancel();
    }
    try {
      _httpRequest?.abort();
    } catch (_) {}
    _httpRequest = null;
    _finish();
  }
}

/// Incremental gRPC-Web binary frame parser (`0x00` data, `0x01` compressed data,
/// `0x80` trailer frame).
final class _GrpcWebFrameParser {
  static const int _frameData = 0x00;
  static const int _frameDataCompressed = 0x01;
  static const int _frameTrailers = 0x80;

  final BytesBuilder _buffer = BytesBuilder(copy: false);

  List<GrpcMessage> addChunk(List<int> chunk) {
    if (chunk.isEmpty) return const [];
    _buffer.add(chunk);
    final bytes = _buffer.toBytes();
    var offset = 0;
    final out = <GrpcMessage>[];

    while (bytes.length - offset >= 5) {
      final frameType = bytes[offset];
      final length = ByteData.sublistView(
        bytes,
        offset + 1,
        offset + 5,
      ).getUint32(0, Endian.big);
      if (bytes.length - offset < 5 + length) {
        break;
      }

      final payload = Uint8List.sublistView(
        bytes,
        offset + 5,
        offset + 5 + length,
      );
      offset += 5 + length;

      if (frameType == _frameData) {
        out.add(GrpcData(payload, isCompressed: false));
      } else if (frameType == _frameDataCompressed) {
        out.add(GrpcData(gzip.decode(payload), isCompressed: false));
      } else if ((frameType & _frameTrailers) != 0) {
        final raw = utf8.decode(payload, allowMalformed: true);
        out.add(GrpcMetadata(_parseTrailers(raw)));
      } else {
        throw GrpcError.unimplemented(
          'Unsupported gRPC-Web frame type: 0x${frameType.toRadixString(16)}',
        );
      }
    }

    _buffer.clear();
    if (offset < bytes.length) {
      _buffer.add(Uint8List.sublistView(bytes, offset));
    }
    return out;
  }

  static Map<String, String> _parseTrailers(String raw) {
    final headers = <String, String>{};
    for (final line in raw.split(RegExp(r'\r?\n'))) {
      if (line.isEmpty) continue;
      final colon = line.indexOf(':');
      if (colon <= 0) continue;
      final key = line.substring(0, colon).trim().toLowerCase();
      final value = line.substring(colon + 1).trim();
      if (key.isNotEmpty) {
        headers[key] = value;
      }
    }
    return headers;
  }
}
