import 'dart:typed_data';

import 'package:flutter_test/flutter_test.dart';
import 'package:grpc/grpc.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:intochat_os_flutter_shell/src/core/grpc_web_io_channel.dart';

Uint8List _frameData(List<int> payload) {
  final header = ByteData(5)
    ..setUint8(0, 0)
    ..setUint32(1, payload.length, Endian.big);
  return Uint8List.fromList([...header.buffer.asUint8List(), ...payload]);
}

Uint8List _frameTrailers(String trailers) {
  final bytes = trailers.codeUnits;
  final header = ByteData(5)
    ..setUint8(0, 0x80)
    ..setUint32(1, bytes.length, Endian.big);
  return Uint8List.fromList([...header.buffer.asUint8List(), ...bytes]);
}

void main() {
  test('HttpGrpcWebClientChannel frames unary POST and decodes data + trailers', () async {
    String? capturedContentType;
    String? capturedGrpcWeb;
    final mockClient = MockClient.streaming((request, bodyStream) async {
      capturedContentType = request.headers['content-type'];
      capturedGrpcWeb = request.headers['x-grpc-web'];
      final responseBytes = Uint8List.fromList([
        ..._frameData([10, 2, 79, 75]),
        ..._frameTrailers('grpc-status: 0\r\n'),
      ]);
      return http.StreamedResponse(
        Stream<List<int>>.value(responseBytes),
        200,
        headers: const {'content-type': 'application/grpc-web+proto'},
      );
    });

    final channel = HttpGrpcWebClientChannel(
      Uri.parse('http://localhost:5310'),
      httpClient: mockClient,
    );
    final method = ClientMethod<List<int>, List<int>>(
      '/intochat.Test/Ping',
      (v) => v,
      (v) => v,
    );

    final result = await channel.createCall(
      method,
      Stream<List<int>>.value(const [1, 2, 3]),
      CallOptions(),
    ).response.first;

    expect(capturedContentType, 'application/grpc-web+proto');
    expect(capturedGrpcWeb, '1');
    expect(result, [10, 2, 79, 75]);
    await channel.shutdown();
  });
}
