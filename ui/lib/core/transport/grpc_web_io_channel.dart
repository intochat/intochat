import 'dart:async';
import 'dart:typed_data';

import 'package:grpc/grpc.dart';
import 'package:grpc/grpc_connection_interface.dart';
import 'package:http/http.dart' as http;

/// HTTP/1.1 gRPC-Web transport for `dart:io` (Windows/macOS/Linux Desktop).
///
/// Kestrel on cleartext `http://` uses HTTP/1.1 for `UseGrpcWeb()`, while
/// `package:grpc`'s `ClientChannel` uses raw `h2c` prior-knowledge. This
/// channel frames unary and server-streaming calls as `application/grpc-web+proto`
/// over `package:http`.
class HttpGrpcWebClientChannel extends ClientChannelBase {
  HttpGrpcWebClientChannel(this.uri, {http.Client? httpClient})
    : _httpClient = httpClient ?? http.Client(),
      _ownsClient = httpClient == null;

  final Uri uri;
  final http.Client _httpClient;
  final bool _ownsClient;

  @override
  ClientConnection createConnection() =>
      _HttpGrpcWebConnection(uri, _httpClient);

  @override
  Future<void> shutdown() async {
    if (_ownsClient) _httpClient.close();
  }

  @override
  Future<void> terminate() async {
    if (_ownsClient) _httpClient.close();
  }
}

class _HttpGrpcWebConnection extends ClientConnection {
  _HttpGrpcWebConnection(this.uri, this._httpClient);

  final Uri uri;
  final http.Client _httpClient;

  @override
  String get authority => uri.authority;

  @override
  String get scheme => uri.scheme;

  @override
  void Function(ConnectionState)? onStateChanged;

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
    return _HttpGrpcWebTransportStream(
      uri: uri.resolve(path),
      httpClient: _httpClient,
      metadata: metadata,
      timeout: timeout,
      onRequestFailure: onRequestFailure,
    );
  }

  @override
  Future<void> shutdown() async {}

  @override
  Future<void> terminate() async {}
}

class _HttpGrpcWebTransportStream implements GrpcTransportStream {
  _HttpGrpcWebTransportStream({
    required this.uri,
    required this.httpClient,
    required this.metadata,
    required this.timeout,
    required this.onRequestFailure,
  }) {
    _outgoing.stream.listen(
      _onOutgoingMessage,
      onDone: _sendRequest,
      onError: (Object error, StackTrace st) {
        onRequestFailure(GrpcError.internal(error.toString()), st);
      },
    );
  }

  final Uri uri;
  final http.Client httpClient;
  final Map<String, String> metadata;
  final Duration? timeout;
  final ErrorHandler onRequestFailure;

  final StreamController<GrpcMessage> _incoming =
      StreamController<GrpcMessage>();
  final StreamController<List<int>> _outgoing = StreamController<List<int>>();
  final BytesBuilder _requestBody = BytesBuilder(copy: false);
  bool _closed = false;

  @override
  Stream<GrpcMessage> get incomingMessages => _incoming.stream;

  @override
  StreamSink<List<int>> get outgoingMessages => _outgoing.sink;

  void _onOutgoingMessage(List<int> data) {
    final header = ByteData(5)
      ..setUint8(0, 0)
      ..setUint32(1, data.length, Endian.big);
    _requestBody.add(header.buffer.asUint8List());
    _requestBody.add(data);
  }

  Future<void> _sendRequest() async {
    if (_closed) return;
    try {
      final request = http.Request('POST', uri)
        ..headers.addAll(metadata)
        ..headers['content-type'] = 'application/grpc-web+proto'
        ..headers['x-grpc-web'] = '1'
        ..bodyBytes = _requestBody.takeBytes();

      final sendFuture = httpClient.send(request);
      final response = timeout != null
          ? await sendFuture.timeout(timeout!)
          : await sendFuture;

      if (_closed) return;
      _incoming.add(GrpcMetadata(response.headers));

      if (response.statusCode != 200) {
        _incoming.addError(
          GrpcError.unavailable(
            'HTTP ${response.statusCode} from gRPC-Web endpoint ${uri.path}',
          ),
        );
        await _incoming.close();
        return;
      }

      final buffer = <int>[];
      await for (final chunk in response.stream) {
        if (_closed) break;
        buffer.addAll(chunk);
        _drainFrames(buffer);
      }

      if (!_closed && !_incoming.isClosed) {
        await _incoming.close();
      }
    } on TimeoutException catch (e, st) {
      if (!_closed) {
        onRequestFailure(
          GrpcError.deadlineExceeded(e.message ?? 'Deadline exceeded'),
          st,
        );
        if (!_incoming.isClosed) await _incoming.close();
      }
    } catch (e, st) {
      if (!_closed) {
        onRequestFailure(GrpcError.unavailable(e.toString()), st);
        if (!_incoming.isClosed) await _incoming.close();
      }
    }
  }

  void _drainFrames(List<int> buffer) {
    while (buffer.length >= 5) {
      final flag = buffer[0];
      final length =
          (buffer[1] << 24) | (buffer[2] << 16) | (buffer[3] << 8) | buffer[4];
      if (buffer.length < 5 + length) return;

      final payload = Uint8List.fromList(buffer.sublist(5, 5 + length));
      buffer.removeRange(0, 5 + length);

      if ((flag & 0x80) != 0) {
        final trailers = <String, String>{};
        final text = String.fromCharCodes(payload);
        for (final line in text.split('\r\n')) {
          final colon = line.indexOf(':');
          if (colon > 0) {
            trailers[line.substring(0, colon).trim().toLowerCase()] = line
                .substring(colon + 1)
                .trim();
          }
        }
        _incoming.add(GrpcMetadata(trailers));
      } else {
        _incoming.add(GrpcData(payload, isCompressed: (flag & 0x01) != 0));
      }
    }
  }

  @override
  Future<void> terminate() async {
    _closed = true;
    if (!_incoming.isClosed) {
      await _incoming.close();
    }
  }
}
