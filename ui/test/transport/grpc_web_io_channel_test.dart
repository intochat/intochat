import 'dart:async';
import 'dart:convert';
import 'dart:typed_data';

import 'package:flutter_test/flutter_test.dart';
import 'package:grpc/grpc.dart' as grpc;
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/wire/generated/neurons.pb.dart' as pb;

Uint8List _frameData(List<int> payload, {int flag = 0x00}) {
  final header = ByteData(5)
    ..setUint8(0, flag)
    ..setUint32(1, payload.length, Endian.big);
  return Uint8List(5 + payload.length)
    ..setRange(0, 5, header.buffer.asUint8List())
    ..setRange(5, 5 + payload.length, payload);
}

Uint8List _frameTrailers(String trailersText) =>
    _frameData(utf8.encode(trailersText), flag: 0x80);

void main() {
  test('HttpGrpcWebClientChannel frames unary POST with application/grpc-web+proto and 5-byte length prefix', () async {
    String? capturedContentType;
    String? capturedGrpcWebHeader;
    Uint8List? capturedBody;

    final mockHttp = MockClient.streaming((request, bodyStream) async {
      capturedContentType = request.headers['content-type'];
      capturedGrpcWebHeader = request.headers['x-grpc-web'];
      capturedBody = await bodyStream.toBytes();

      final bytes = Uint8List.fromList([
        ..._frameData(const []),
        ..._frameTrailers('grpc-status: 0\r\n'),
      ]);
      return http.StreamedResponse(Stream.value(bytes), 200);
    });

    final channel = NeuronChannel(
      Uri.parse('http://127.0.0.1:5050'),
      httpClient: mockHttp,
    );
    await channel.call('owner', 'chat.history', 'default', 'ReadHistoryAsync', [
      false,
    ]);

    expect(capturedContentType, 'application/grpc-web+proto');
    expect(capturedGrpcWebHeader, '1');
    expect(capturedBody, isNotNull);
    expect(capturedBody!.length, greaterThanOrEqualTo(5));

    final header = ByteData.sublistView(capturedBody!, 0, 5);
    expect(header.getUint8(0), 0x00);
    final payloadLength = header.getUint32(1, Endian.big);
    expect(capturedBody!.length, 5 + payloadLength);

    final decodedRequest = pb.CallRequest.fromBuffer(capturedBody!.sublist(5));
    expect(decodedRequest.brainId, 'owner');
    expect(decodedRequest.contract, 'chat.history');
    expect(decodedRequest.key, 'default');
    expect(decodedRequest.method, 'ReadHistoryAsync');
    expect(jsonDecode(utf8.decode(decodedRequest.arguments)), [false]);

    await channel.shutdown();
  });

  test('HttpGrpcWebClientChannel decodes responses when 5-byte frame headers and payloads are split across chunks', () async {
    final reply = pb.CallReply(
      result: utf8.encode(jsonEncode({'ok': true, 'count': 42})),
    );
    final dataFrame = _frameData(reply.writeToBuffer());
    final trailerFrame = _frameTrailers('grpc-status: 0\r\n');

    // Deliberately split both the 5-byte data header and 5-byte trailer header across chunks.
    final chunks = <List<int>>[
      dataFrame.sublist(0, 2),
      dataFrame.sublist(2, 5),
      dataFrame.sublist(5, 9),
      dataFrame.sublist(9),
      trailerFrame.sublist(0, 1),
      trailerFrame.sublist(1, 5),
      trailerFrame.sublist(5, 11),
      trailerFrame.sublist(11),
    ];

    final mockHttp = MockClient.streaming((request, bodyStream) async {
      await bodyStream.drain<void>();
      return http.StreamedResponse(Stream.fromIterable(chunks), 200);
    });

    final channel = NeuronChannel(
      Uri.parse('http://127.0.0.1:5050'),
      httpClient: mockHttp,
    );
    final result = await channel.call(
      'owner',
      'chat.history',
      'default',
      'WriteAsync',
      const [],
    );

    expect(result, {'ok': true, 'count': 42});
    await channel.shutdown();
  });

  test('HttpGrpcWebClientChannel surfaces non-200 HTTP responses as GrpcError.unavailable', () async {
    final mockHttp = MockClient.streaming((request, bodyStream) async {
      await bodyStream.drain<void>();
      return http.StreamedResponse(const Stream.empty(), 503);
    });

    final channel = NeuronChannel(
      Uri.parse('http://127.0.0.1:5050'),
      httpClient: mockHttp,
    );

    await expectLater(
      channel.call('owner', 'chat.history', 'default', 'WriteAsync', const []),
      throwsA(
        isA<grpc.GrpcError>()
            .having((e) => e.code, 'code', grpc.StatusCode.unavailable)
            .having((e) => e.message, 'message', contains('HTTP 503')),
      ),
    );
    await channel.shutdown();
  });

  test('HttpGrpcWebClientChannel surfaces non-zero grpc-status trailers as GrpcError', () async {
    final mockHttp = MockClient.streaming((request, bodyStream) async {
      await bodyStream.drain<void>();
      final bytes = _frameTrailers(
        'grpc-status: ${grpc.StatusCode.permissionDenied}\r\n'
        'grpc-message: access denied\r\n',
      );
      return http.StreamedResponse(Stream.value(bytes), 200);
    });

    final channel = NeuronChannel(
      Uri.parse('http://127.0.0.1:5050'),
      httpClient: mockHttp,
    );

    await expectLater(
      channel.call('owner', 'chat.history', 'default', 'WriteAsync', const []),
      throwsA(
        isA<grpc.GrpcError>()
            .having((e) => e.code, 'code', grpc.StatusCode.permissionDenied)
            .having((e) => e.message, 'message', contains('access denied')),
      ),
    );
    await channel.shutdown();
  });

  test('HttpGrpcWebClientChannel fails with GrpcError.deadlineExceeded when call times out', () async {
    final stalled = Completer<http.StreamedResponse>();
    final mockHttp = MockClient.streaming((request, bodyStream) {
      unawaited(bodyStream.drain<void>());
      return stalled.future;
    });

    final channel = NeuronChannel(
      Uri.parse('http://127.0.0.1:5050'),
      httpClient: mockHttp,
      callTimeout: const Duration(milliseconds: 50),
    );

    await expectLater(
      channel.call('owner', 'chat.history', 'default', 'WriteAsync', const []),
      throwsA(
        isA<grpc.GrpcError>().having(
          (e) => e.code,
          'code',
          grpc.StatusCode.deadlineExceeded,
        ),
      ),
    );
    await channel.shutdown();
  });
}
