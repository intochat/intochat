import 'dart:async';
import 'dart:convert';
import 'dart:io';
import 'dart:typed_data';

import 'package:fixnum/fixnum.dart';
import 'package:grpc/grpc.dart' as grpc;
import 'package:intochat_os_flutter_shell/src/core/neuron_channel.dart';
import 'package:intochat_os_flutter_shell/src/generated/neurons.pb.dart' as pb;
import 'package:test/test.dart';

Uint8List _encodeFrame(int frameType, List<int> payload) {
  final out = Uint8List(5 + payload.length);
  out[0] = frameType;
  ByteData.sublistView(out, 1, 5).setUint32(0, payload.length, Endian.big);
  out.setRange(5, 5 + payload.length, payload);
  return out;
}

Uint8List _dataFrame(List<int> payload) => _encodeFrame(0x00, payload);

Uint8List _trailerFrame(Map<String, String> trailers) {
  final text = trailers.entries.map((e) => '${e.key}: ${e.value}\r\n').join();
  return _encodeFrame(0x80, utf8.encode(text));
}

Uint8List _decodeSingleRequestPayload(Uint8List rawBody) {
  expect(rawBody.length, greaterThanOrEqualTo(5));
  expect(rawBody[0], 0x00);
  final len = ByteData.sublistView(rawBody, 1, 5).getUint32(0, Endian.big);
  expect(rawBody.length, 5 + len);
  return Uint8List.sublistView(rawBody, 5, 5 + len);
}

void main() {
  setUpAll(() {
    HttpOverrides.global = null;
  });

  group('neuron_channel_io HTTP/1.1 gRPC-Web transport', () {
    test(
      'unary call succeeds over plaintext HTTP/1.1 and forwards headers',
      () async {
        String? capturedPath;
        String? capturedContentType;
        String? capturedXGrpcWeb;
        String? capturedAccept;
        String? capturedAuth;
        String? capturedCookie;
        pb.CallRequest? capturedReq;

        final server = await HttpServer.bind(InternetAddress.loopbackIPv4, 0);
        addTearDown(() => server.close(force: true));

        server.listen((request) async {
          capturedPath = request.uri.path;
          capturedContentType = request.headers.value('content-type');
          capturedXGrpcWeb = request.headers.value('x-grpc-web');
          capturedAccept = request.headers.value('accept');
          capturedAuth = request.headers.value('authorization');
          capturedCookie = request.headers.value('cookie');

          final raw = BytesBuilder();
          await for (final chunk in request) {
            raw.add(chunk);
          }
          capturedReq = pb.CallRequest.fromBuffer(
            _decodeSingleRequestPayload(raw.toBytes()),
          );

          final reply = pb.CallReply(
            result: utf8.encode(
              jsonEncode({
                'storages': ['local', 'gdrive'],
              }),
            ),
          );
          request.response.statusCode = HttpStatus.ok;
          request.response.headers.set(
            'content-type',
            'application/grpc-web+proto',
          );
          request.response.add(_dataFrame(reply.writeToBuffer()));
          request.response.add(_trailerFrame({'grpc-status': '0'}));
          await request.response.close();
        });

        final channel = NeuronChannel(
          Uri.parse('http://127.0.0.1:${server.port}'),
          authorization: 'Bearer test-token',
          sessionHeaders: () => {'cookie': 'intochat_session=abc123'},
        );
        addTearDown(channel.shutdown);

        final result = await channel.call(
          'brain-1',
          'files.browser',
          'default',
          'ListStorages',
          const [],
        );

        expect(capturedPath, '/intochat.os.Neurons/Call');
        expect(capturedContentType, 'application/grpc-web+proto');
        expect(capturedXGrpcWeb, '1');
        expect(capturedAccept, 'application/grpc-web+proto');
        expect(capturedAuth, 'Bearer test-token');
        expect(capturedCookie, 'intochat_session=abc123');
        expect(capturedReq?.brainId, 'brain-1');
        expect(capturedReq?.contract, 'files.browser');
        expect(capturedReq?.method, 'ListStorages');
        expect(result, {
          'storages': ['local', 'gdrive'],
        });
      },
    );

    test(
      'unary call propagates non-zero grpc-status from trailer frame',
      () async {
        final server = await HttpServer.bind(InternetAddress.loopbackIPv4, 0);
        addTearDown(() => server.close(force: true));

        server.listen((request) async {
          await request.drain<void>();
          request.response.statusCode = HttpStatus.ok;
          request.response.headers.set(
            'content-type',
            'application/grpc-web+proto',
          );
          request.response.add(
            _trailerFrame({
              'grpc-status': '${grpc.StatusCode.invalidArgument}',
              'grpc-message': 'A%20storage%20item%20id%20is%20required',
            }),
          );
          await request.response.close();
        });

        final channel = NeuronChannel(
          Uri.parse('http://127.0.0.1:${server.port}'),
        );
        addTearDown(channel.shutdown);

        await expectLater(
          channel.call('brain-1', 'files.browser', 'default', 'CreateFolder', [
            'local',
            '',
            'NewFolder',
          ]),
          throwsA(
            isA<grpc.GrpcError>()
                .having((e) => e.code, 'code', grpc.StatusCode.invalidArgument)
                .having(
                  (e) => e.message,
                  'message',
                  'A storage item id is required',
                ),
          ),
        );
      },
    );

    test(
      'server-streaming watch delivers chunked signals and closes cleanly',
      () async {
        final server = await HttpServer.bind(InternetAddress.loopbackIPv4, 0);
        addTearDown(() => server.close(force: true));

        server.listen((request) async {
          expect(request.uri.path, '/intochat.os.Neurons/Watch');
          final raw = BytesBuilder();
          await for (final chunk in request) {
            raw.add(chunk);
          }
          final watchReq = pb.WatchRequest.fromBuffer(
            _decodeSingleRequestPayload(raw.toBytes()),
          );
          expect(watchReq.brainId, 'brain-1');
          expect(watchReq.sources.single.contract, 'files.browser');

          request.response.statusCode = HttpStatus.ok;
          request.response.bufferOutput = false;
          request.response.headers.set(
            'content-type',
            'application/grpc-web+proto',
          );

          final env1 = pb.SignalEnvelope(
            source: 'files.browser/default',
            type: 'files.changed',
            publisher: 'kernel',
            sequence: Int64(1),
            payload: utf8.encode(
              jsonEncode({'kind': 'created', 'name': 'a.txt'}),
            ),
            serverTimeMs: Int64(1000),
          );
          final env2 = pb.SignalEnvelope(
            source: 'files.browser/default',
            type: 'files.changed',
            publisher: 'kernel',
            sequence: Int64(2),
            payload: utf8.encode(
              jsonEncode({'kind': 'renamed', 'name': 'b.txt'}),
            ),
            serverTimeMs: Int64(2000),
          );

          // Send frame 1 split across two chunks to verify incremental framing.
          final frame1 = _dataFrame(env1.writeToBuffer());
          request.response.add(frame1.sublist(0, 7));
          await request.response.flush();
          await Future<void>.delayed(const Duration(milliseconds: 20));
          request.response.add(frame1.sublist(7));
          await request.response.flush();

          // Send frame 2 + trailers.
          await Future<void>.delayed(const Duration(milliseconds: 20));
          request.response.add(_dataFrame(env2.writeToBuffer()));
          request.response.add(_trailerFrame({'grpc-status': '0'}));
          await request.response.close();
        });

        final channel = NeuronChannel(
          Uri.parse('http://127.0.0.1:${server.port}'),
        );
        addTearDown(channel.shutdown);

        final signals = await channel.watch('brain-1', const [
          WatchSourceSpec('files.browser', 'default', ['files.changed']),
        ]).toList();

        expect(signals, hasLength(2));
        expect(signals[0].sequence, 1);
        expect(signals[0].type, 'files.changed');
        expect(signals[0].payload, {'kind': 'created', 'name': 'a.txt'});
        expect(signals[1].sequence, 2);
        expect(signals[1].payload, {'kind': 'renamed', 'name': 'b.txt'});
      },
    );

    test(
      'server-streaming watch cancels cleanly on subscription cancel',
      () async {
        final server = await HttpServer.bind(InternetAddress.loopbackIPv4, 0);
        addTearDown(() => server.close(force: true));

        final firstSent = Completer<void>();
        server.listen((request) async {
          await request.drain<void>();
          request.response.statusCode = HttpStatus.ok;
          request.response.bufferOutput = false;
          request.response.headers.set(
            'content-type',
            'application/grpc-web+proto',
          );
          final env = pb.SignalEnvelope(
            source: 'files.browser/default',
            type: 'files.changed',
            publisher: 'kernel',
            sequence: Int64(1),
            payload: utf8.encode(jsonEncode({'ok': true})),
            serverTimeMs: Int64(1000),
          );
          request.response.add(_dataFrame(env.writeToBuffer()));
          await request.response.flush();
          firstSent.complete();
          // Keep stream open until client disconnects or server closes.
        });

        final channel = NeuronChannel(
          Uri.parse('http://127.0.0.1:${server.port}'),
        );
        addTearDown(channel.shutdown);

        final received = Completer<NeuronSignal>();
        final sub = channel
            .watch('brain-1', const [
              WatchSourceSpec('files.browser', 'default', ['files.changed']),
            ])
            .listen((signal) {
              if (!received.isCompleted) received.complete(signal);
            });

        await firstSent.future;
        final first = await received.future;
        expect(first.payload, {'ok': true});
        await sub.cancel();
      },
    );
  });
}
