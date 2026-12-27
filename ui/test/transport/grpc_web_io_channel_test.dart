import 'dart:typed_data';

import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';

void main() {
  test('HttpGrpcWebClientChannel frames unary POST with application/grpc-web+proto', () async {
    String? capturedContentType;
    final mockHttp = MockClient.streaming((request, _) async {
      capturedContentType = request.headers['content-type'];
      final trailer = Uint8List.fromList('grpc-status: 0\r\n'.codeUnits);
      final trailerHeader = ByteData(5)
        ..setUint8(0, 0x80)
        ..setUint32(1, trailer.length, Endian.big);
      final bytes = Uint8List(5 + 5 + trailer.length)
        ..setRange(0, 5, const [0, 0, 0, 0, 0])
        ..setRange(5, 10, trailerHeader.buffer.asUint8List())
        ..setRange(10, 10 + trailer.length, trailer);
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
    await channel.shutdown();
  });
}
