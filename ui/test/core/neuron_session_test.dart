import 'dart:convert';
import 'dart:io';
import 'dart:typed_data';

import 'package:grpc/grpc.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/src/generated/neurons.pbgrpc.dart'
    as rpc;
import 'package:test/test.dart';

Uint8List _encodeFrame(int frameType, List<int> payload) {
  final out = Uint8List(5 + payload.length);
  out[0] = frameType;
  ByteData.sublistView(out, 1, 5).setUint32(0, payload.length, Endian.big);
  out.setRange(5, 5 + payload.length, payload);
  return out;
}

Uint8List _decodeFrame(Uint8List body) {
  final len = ByteData.sublistView(body, 1, 5).getUint32(0, Endian.big);
  return Uint8List.sublistView(body, 5, 5 + len);
}

final class _GrpcWebTestServer {
  _GrpcWebTestServer._(this._server);

  final HttpServer _server;
  final received = <Map<String, String>>[];
  final watches = <rpc.WatchRequest>[];
  Duration callDelay = Duration.zero;

  int get port => _server.port;

  static Future<_GrpcWebTestServer> start() async {
    final httpServer = await HttpServer.bind(InternetAddress.loopbackIPv4, 0);
    final instance = _GrpcWebTestServer._(httpServer);
    httpServer.listen(instance._handle);
    return instance;
  }

  Future<void> _handle(HttpRequest request) async {
    final headers = <String, String>{};
    request.headers.forEach((name, values) {
      headers[name.toLowerCase()] = values.join(', ');
    });
    received.add(headers);

    final raw = BytesBuilder();
    await for (final chunk in request) {
      raw.add(chunk);
    }
    final payload = _decodeFrame(raw.toBytes());

    request.response.statusCode = HttpStatus.ok;
    request.response.headers.set('content-type', 'application/grpc-web+proto');

    if (request.uri.path == '/intochat.os.Neurons/Call') {
      if (callDelay > Duration.zero) {
        await Future<void>.delayed(callDelay);
      }
      final reply = rpc.CallReply(result: utf8.encode('{}'));
      request.response.add(_encodeFrame(0x00, reply.writeToBuffer()));
      request.response.add(
        _encodeFrame(0x80, utf8.encode('grpc-status: 0\r\n')),
      );
      await request.response.close();
      return;
    }

    if (request.uri.path == '/intochat.os.Neurons/Watch') {
      watches.add(rpc.WatchRequest.fromBuffer(payload));
      final env = rpc.SignalEnvelope();
      request.response.add(_encodeFrame(0x00, env.writeToBuffer()));
      request.response.add(
        _encodeFrame(0x80, utf8.encode('grpc-status: 0\r\n')),
      );
      await request.response.close();
      return;
    }

    request.response.add(
      _encodeFrame(0x80, utf8.encode('grpc-status: 12\r\n')),
    );
    await request.response.close();
  }

  Future<void> shutdown() => _server.close(force: true);
}

void main() {
  setUpAll(() {
    HttpOverrides.global = null;
  });

  test('signedInNativeCallsAndWatchesCarryTheCurrentSessionCookie', () async {
    final server = await _GrpcWebTestServer.start();
    addTearDown(server.shutdown);
    var cookie = 'session=vlad-session';
    final client = IntoChatOSUiClient(
      baseUri: Uri.parse('http://127.0.0.1:${server.port}'),
      httpClient: MockClient(
        (request) async => http.Response(
          '{"principalId":"vlad","accountId":"account-id","brainId":"personal-brain"}',
          200,
          headers: {'set-cookie': '$cookie; HttpOnly; Path=/'},
        ),
      ),
    );
    addTearDown(client.close);
    // Constructing a channel before sign-in must not freeze anonymous metadata.
    final channel = client.channel;
    await client.signIn('vlad', 'test-password');
    await channel.call('personal-brain', 'Contract', 'key', 'Read', []);
    await channel.watch('personal-brain', []).toList();
    expect(server.received.map((m) => m['cookie']), [
      'session=vlad-session',
      'session=vlad-session',
    ]);
    cookie = 'session=renewed-session';
    await client.readSession();
    await channel.call('personal-brain', 'Contract', 'key', 'Read', []);
    expect(server.received.last['cookie'], 'session=renewed-session');
  });

  test('anonymousAndBasicClientsKeepTheirExistingBehavior', () async {
    final server = await _GrpcWebTestServer.start();
    addTearDown(server.shutdown);
    for (final credentials in [
      null,
      const BasicCredentials(username: 'ops', password: 'test'),
    ]) {
      final client = IntoChatOSUiClient(
        baseUri: Uri.parse('http://127.0.0.1:${server.port}'),
        credentials: credentials,
      );
      addTearDown(client.close);
      await client.channel.call('owner', 'Contract', 'key', 'Read', []);
      expect(server.received.last['cookie'], isNull);
      expect(
        server.received.last['authorization'],
        credentials?.authorizationHeader,
      );
    }
  });

  test("a screen's node watches ride one Watch call to the server", () async {
    final server = await _GrpcWebTestServer.start();
    addTearDown(server.shutdown);
    final client = IntoChatOSUiClient(
      baseUri: Uri.parse('http://127.0.0.1:${server.port}'),
    );
    addTearDown(client.close);
    final subscriptions = [
      for (final node in [
        ('view', 'owner/apps/a/view'),
        ('view', 'owner/apps/b/view'),
        ('viewport', 'owner/apps/a'),
      ])
        client.watchNode('owner', node.$1, node.$2).listen((_) {}),
    ];
    await Future<void>.delayed(const Duration(milliseconds: 300));
    expect(server.watches, hasLength(1));
    expect(server.watches.single.sources.map((s) => s.key), [
      'owner/apps/a/view',
      'owner/apps/b/view',
      'owner/apps/a',
    ]);
    for (final subscription in subscriptions) {
      await subscription.cancel();
    }
  });

  test('a call past its deadline fails with DEADLINE_EXCEEDED', () async {
    final server = await _GrpcWebTestServer.start()
      ..callDelay = const Duration(seconds: 2);
    addTearDown(server.shutdown);
    final channel = NeuronChannel(
      Uri.parse('http://127.0.0.1:${server.port}'),
      callTimeout: const Duration(milliseconds: 100),
    );
    addTearDown(channel.shutdown);
    await expectLater(
      channel.call('owner', 'Contract', 'key', 'Read', []),
      throwsA(
        isA<GrpcError>().having(
          (e) => e.code,
          'code',
          StatusCode.deadlineExceeded,
        ),
      ),
    );
  });
}
