import 'dart:convert';
import 'dart:io';

import 'package:fixnum/fixnum.dart';
import 'package:grpc/grpc.dart' as grpc;
import 'package:intochat_os_flutter_shell/src/core/neuron_channel.dart';
import 'package:intochat_os_flutter_shell/src/core/neuron_channel_io.dart';
import 'package:intochat_os_flutter_shell/src/generated/neurons.pb.dart' as pb;
import 'package:intochat_os_flutter_shell/src/generated/neurons.pbgrpc.dart'
    as rpc;
import 'package:test/test.dart';

final class _TestNeuronsService extends rpc.NeuronsServiceBase {
  final List<Map<String, String>> capturedMetadata = [];
  pb.CallRequest? lastCall;
  pb.WatchRequest? lastWatch;
  Duration callDelay = Duration.zero;
  grpc.GrpcError? nextError;

  @override
  Future<pb.CallReply> call(
    grpc.ServiceCall call,
    pb.CallRequest request,
  ) async {
    capturedMetadata.add(Map<String, String>.from(call.clientMetadata ?? {}));
    lastCall = request;
    if (nextError != null) {
      final err = nextError!;
      nextError = null;
      throw err;
    }
    if (callDelay > Duration.zero) {
      await Future<void>.delayed(callDelay);
    }
    return pb.CallReply(
      result: utf8.encode(
        jsonEncode({
          'storages': ['local', 'gdrive'],
        }),
      ),
    );
  }

  @override
  Stream<pb.SignalEnvelope> watch(
    grpc.ServiceCall call,
    pb.WatchRequest request,
  ) async* {
    capturedMetadata.add(Map<String, String>.from(call.clientMetadata ?? {}));
    lastWatch = request;
    yield pb.SignalEnvelope(
      source: 'view:files',
      type: 'changed',
      publisher: 'files',
      sequence: Int64(7),
      serverTimeMs: Int64(1700000000000),
      payload: utf8.encode(jsonEncode({'path': '/tmp'})),
    );
  }

  @override
  Future<pb.NeuronStateReply> readState(
    grpc.ServiceCall call,
    pb.NeuronStateRequest request,
  ) async => pb.NeuronStateReply();

  @override
  Stream<pb.SignalEnvelope> follow(
    grpc.ServiceCall call,
    pb.FollowRequest request,
  ) => const Stream.empty();

  @override
  Stream<pb.BrainActivityFrameProto> streamBrainActivity(
    grpc.ServiceCall call,
    pb.StreamBrainActivityRequest request,
  ) => const Stream.empty();

  @override
  Future<pb.InspectBrainElementReply> inspectBrainElement(
    grpc.ServiceCall call,
    pb.InspectBrainElementRequest request,
  ) async => pb.InspectBrainElementReply();

  @override
  Future<pb.SynapsesReply> getSynapses(
    grpc.ServiceCall call,
    pb.BrainScopeRequest request,
  ) async => pb.SynapsesReply();

  @override
  Future<pb.SynapseProto> connectSynapse(
    grpc.ServiceCall call,
    pb.ConnectSynapseRequest request,
  ) async => pb.SynapseProto();

  @override
  Future<pb.DisconnectSynapseReply> disconnectSynapse(
    grpc.ServiceCall call,
    pb.DisconnectSynapseRequest request,
  ) async => pb.DisconnectSynapseReply();

  @override
  Future<pb.SendSignalReply> sendSignal(
    grpc.ServiceCall call,
    pb.SendSignalRequest request,
  ) async => pb.SendSignalReply();

  @override
  Future<pb.BrainImpulseProto> askSignal(
    grpc.ServiceCall call,
    pb.AskSignalRequest request,
  ) async => pb.BrainImpulseProto();

  @override
  Stream<pb.BrainImpulseProto> propagateSignal(
    grpc.ServiceCall call,
    pb.SendSignalRequest request,
  ) => const Stream.empty();

  @override
  Future<pb.LearnOutcomeReply> learnOutcome(
    grpc.ServiceCall call,
    pb.LearnOutcomeRequest request,
  ) async => pb.LearnOutcomeReply();
}

void main() {
  group('neuron_channel_io HTTP/2 gRPC transport', () {
    test(
      'unary call forwards auth/session headers and decodes reply',
      () async {
        final service = _TestNeuronsService();
        final server = grpc.Server.create(services: [service]);
        await server.serve(address: InternetAddress.loopbackIPv4, port: 0);
        addTearDown(server.shutdown);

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

        expect(result, {
          'storages': ['local', 'gdrive'],
        });
        expect(
          service.capturedMetadata.single['authorization'],
          'Bearer test-token',
        );
        expect(
          service.capturedMetadata.single['cookie'],
          'intochat_session=abc123',
        );
        expect(service.lastCall?.brainId, 'brain-1');
        expect(service.lastCall?.contract, 'files.browser');
        expect(service.lastCall?.method, 'ListStorages');
      },
    );

    test('server-streaming watch delivers NeuronSignal events', () async {
      final service = _TestNeuronsService();
      final server = grpc.Server.create(services: [service]);
      await server.serve(address: InternetAddress.loopbackIPv4, port: 0);
      addTearDown(server.shutdown);

      final channel = NeuronChannel(
        Uri.parse('http://127.0.0.1:${server.port}'),
      );
      addTearDown(channel.shutdown);

      final signals = await channel.watch('brain-1', [
        const WatchSourceSpec('view', 'files', ['changed']),
      ]).toList();

      expect(signals, hasLength(1));
      expect(signals.single.source, 'view:files');
      expect(signals.single.type, 'changed');
      expect(signals.single.sequence, 7);
      expect(signals.single.payload, {'path': '/tmp'});
    });

    test('maps gRPC errors and respects call deadline', () async {
      final service = _TestNeuronsService()
        ..nextError = const grpc.GrpcError.permissionDenied('forbidden');
      final server = grpc.Server.create(services: [service]);
      await server.serve(address: InternetAddress.loopbackIPv4, port: 0);
      addTearDown(server.shutdown);

      final channel = NeuronChannel(
        Uri.parse('http://127.0.0.1:${server.port}'),
        callTimeout: const Duration(milliseconds: 120),
      );
      addTearDown(channel.shutdown);

      await expectLater(
        channel.call('brain-1', 'c', 'k', 'M', const []),
        throwsA(
          isA<grpc.GrpcError>().having(
            (e) => e.code,
            'code',
            grpc.StatusCode.permissionDenied,
          ),
        ),
      );

      service.callDelay = const Duration(seconds: 2);
      await expectLater(
        channel.call('brain-1', 'c', 'k', 'M', const []),
        throwsA(
          isA<grpc.GrpcError>().having(
            (e) => e.code,
            'code',
            grpc.StatusCode.deadlineExceeded,
          ),
        ),
      );
    });

    test('unix uri derives sibling .h2c socket when present', () async {
      final dir = Directory.systemTemp.createTempSync('ino_h2c_test_');
      addTearDown(() => dir.deleteSync(recursive: true));
      final baseSock = File('${dir.path}${Platform.pathSeparator}intochat.sock')
        ..writeAsStringSync('');
      final h2cSock = File(
        '${dir.path}${Platform.pathSeparator}intochat.h2c.sock',
      )..writeAsStringSync('');

      final channelWithH2c = createNeuronChannel(
        Uri(scheme: 'unix', path: baseSock.path),
      );
      expect(channelWithH2c, isA<grpc.ClientChannel>());
      expect(
        ((channelWithH2c as grpc.ClientChannel).host as InternetAddress)
            .address,
        h2cSock.path.replaceAll('\\', '/'),
      );
      await channelWithH2c.shutdown();
    });
  });
}
