import 'dart:convert';
import 'dart:typed_data';

import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';

void main() {
  const attachmentJson = <String, Object?>{
    'id': '0123456789abcdef0123456789abcdef',
    'kind': 'file',
    'fileName': 'plaud.sqlite',
    'mediaType': 'application/vnd.sqlite3',
    'sizeBytes': 0,
    'url': '/ai/attachments/0123456789abcdef0123456789abcdef',
  };

  test('large attachments upload in ordered 8 MiB chunks', () async {
    final total = kChunkedUploadThresholdBytes * 2 + 123;
    final received = BytesBuilder();
    final calls = <String>[];
    final client = IntoChatOSUiClient(
      baseUri: Uri.parse('http://kernel'),
      httpClient: MockClient((request) async {
        calls.add('${request.method} ${request.url.path}');
        if (request.url.path == '/ai/attachments/chunked/init') {
          expect(jsonDecode(request.body)['totalBytes'], total);
          return http.Response(
            jsonEncode({
              'uploadId': 'u0123456789abcdef',
              'chunkSizeBytes': kChunkedUploadThresholdBytes,
            }),
            200,
          );
        }
        if (request.method == 'PUT') {
          expect(
            int.parse(request.url.queryParameters['offset']!),
            received.length,
          );
          received.add(request.bodyBytes);
          return http.Response(
            jsonEncode({'uploadedBytes': received.length}),
            200,
          );
        }
        if (request.url.path.endsWith('/complete')) {
          return http.Response(jsonEncode(attachmentJson), 200);
        }
        return http.Response('', 404);
      }),
    );

    final bytes = Uint8List(total)..[total - 1] = 7;
    final node = await client.uploadAttachment(
      bytes,
      'plaud.sqlite',
      mediaType: 'application/vnd.sqlite3',
    );

    expect(node.fileName, 'plaud.sqlite');
    expect(received.length, total);
    expect(received.toBytes().last, 7);
    expect(calls.where((c) => c.startsWith('PUT')).length, 3);
    expect(calls.first, 'POST /ai/attachments/chunked/init');
    expect(
      calls.last,
      'POST /ai/attachments/chunked/u0123456789abcdef/complete',
    );
  });
}
