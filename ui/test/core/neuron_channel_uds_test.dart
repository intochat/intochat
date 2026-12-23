import 'dart:async';
import 'dart:convert';
import 'dart:io';

import 'package:fixnum/fixnum.dart';
import 'package:grpc/grpc.dart' as grpc;
import 'package:intochat_os_flutter_shell/src/core/host_environment.dart';
import 'package:intochat_os_flutter_shell/src/core/journal_tail_client.dart';
import 'package:intochat_os_flutter_shell/src/core/neuron_channel.dart';
import 'package:intochat_os_flutter_shell/src/core/neuron_channel_io.dart';
import 'package:intochat_os_flutter_shell/src/core/session_http_client_io.dart';
import 'package:intochat_os_flutter_shell/src/core/ui_client.dart';
import 'package:intochat_os_flutter_shell/src/generated/neurons.pb.dart' as pb;
import 'package:intochat_os_flutter_shell/src/generated/neurons.pbgrpc.dart'
    as rpc;
import 'package:test/test.dart';

class _TestUdsNeuronsService extends rpc.NeuronsServiceBase {
  String? lastAuthHeader;
  String? lastPresenceHeader;

  @override
  Future<pb.CallReply> call(
    grpc.ServiceCall call,
    pb.CallRequest request,
  ) async {
    lastAuthHeader = call.clientMetadata?['authorization'];
    lastPresenceHeader = call.clientMetadata?['x-intochat-presence'];
    return pb.CallReply(
      result: utf8.encode(
        jsonEncode({
          'transport': 'unix-uds-h2c',
          'brain': request.brainId,
          'contract': request.contract,
          'method': request.method,
        }),
      ),
    );
  }

  @override
  Stream<pb.SignalEnvelope> watch(
    grpc.ServiceCall call,
    pb.WatchRequest request,
  ) async* {
    yield pb.SignalEnvelope(
      source: 'brain-sovereign/app.ino/default',
      type: 'ViewChanged',
      publisher: 'brain-sovereign/app.ino/default',
      sequence: Int64(7),
      payload: utf8.encode(jsonEncode({'generation': 7})),
      serverTimeMs: Int64(1700000000000),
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
  ) async* {}

  @override
  Stream<pb.BrainActivityFrameProto> streamBrainActivity(
    grpc.ServiceCall call,
    pb.StreamBrainActivityRequest request,
  ) async* {}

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
  ) async => pb.SendSignalReply(causeId: 'c-1');

  @override
  Future<pb.BrainImpulseProto> askSignal(
    grpc.ServiceCall call,
    pb.AskSignalRequest request,
  ) async => pb.BrainImpulseProto(causeId: 'c-1', payloadJson: '{}');

  @override
  Stream<pb.BrainImpulseProto> propagateSignal(
    grpc.ServiceCall call,
    pb.SendSignalRequest request,
  ) async* {}

  @override
  Future<pb.LearnOutcomeReply> learnOutcome(
    grpc.ServiceCall call,
    pb.LearnOutcomeRequest request,
  ) async => pb.LearnOutcomeReply(learned: true);
}

void main() {
  setUpAll(() {
    HttpOverrides.global = null;
  });

  group(
    'Unix Domain Socket (InternetAddressType.unix) Sovereign transport',
    () {
      test('IntoChatOSHostEnv resolves INTOCHAT_KERNEL_UDS to unix:// URI and bare-metal paths', () {
        const env = {
          'INTOCHAT_KERNEL_UDS': '/run/intochat/neurons.sock',
          'INTOCHAT_SOVEREIGN_DRM': '1',
        };
        expect(
          IntoChatOSHostEnv.isSovereignBareMetal(processEnvironment: env),
          isTrue,
        );
        expect(
          IntoChatOSHostEnv.resolveKernelUnixSocketPath(
            processEnvironment: env,
          ),
          '/run/intochat/neurons.sock',
        );
        final uri = IntoChatOSHostEnv.requireUiBaseUri(processEnvironment: env);
        expect(uri.scheme, 'unix');
        expect(uri.path, '/run/intochat/neurons.sock');
        expect(
          IntoChatOSUiClient.talkUri(uri, 'conv-1').toString(),
          'ws://localhost/ai/talk?conversation=conv-1',
        );
      });

      test('createNeuronChannel(unix://) instantiates native HTTP/2 ClientChannel and streams gRPC over real UDS', () async {
        final tempDir = await Directory.systemTemp.createTemp('intochat_uds_');
        addTearDown(() async {
          try {
            await tempDir.delete(recursive: true);
          } catch (_) {}
        });
        final sockPath = '${tempDir.path}${Platform.pathSeparator}neurons.sock';
        final rawChannel = createNeuronChannel(
          Uri(scheme: 'unix', path: sockPath),
        );
        expect(rawChannel, isA<grpc.ClientChannel>());
        await rawChannel.shutdown();

        final service = _TestUdsNeuronsService();
        final grpcServer = grpc.Server.create(services: [service]);
        await grpcServer.serve(
          address: InternetAddress(sockPath, type: InternetAddressType.unix),
          port: 0,
        );
        addTearDown(() => grpcServer.shutdown());

        final channel = NeuronChannel(
          Uri(scheme: 'unix', path: sockPath),
          authorization: 'Basic b3duZXI6c2VjcmV0',
          sessionHeaders: () => {'x-intochat-presence': 'uds-presence-proof'},
        );
        addTearDown(channel.shutdown);

        final reply = await channel.call(
          'brain-sovereign',
          'compute-fabric',
          'node',
          'Read',
          const [],
        );
        expect(reply, {
          'transport': 'unix-uds-h2c',
          'brain': 'brain-sovereign',
          'contract': 'compute-fabric',
          'method': 'Read',
        });
        expect(service.lastAuthHeader, 'Basic b3duZXI6c2VjcmV0');
        expect(service.lastPresenceHeader, 'uds-presence-proof');

        final firstSignal = await channel.watch('brain-sovereign', const [
          WatchSourceSpec('DigitalBrain.IScreen', 'default', ['ViewChanged']),
        ]).first;
        expect(firstSignal.type, 'ViewChanged');
      });

      test('createSessionHttpClient(unix://) routes IntoChatOSUiClient REST cookies & JournalTailClient SSE over UDS', () async {
        final tempDir = await Directory.systemTemp.createTemp('intochat_http_');
        addTearDown(() async {
          try {
            await tempDir.delete(recursive: true);
          } catch (_) {}
        });
        final sockPath = '${tempDir.path}${Platform.pathSeparator}rest.sock';
        final unixAddr = InternetAddress(
          sockPath,
          type: InternetAddressType.unix,
        );

        final server = await HttpServer.bind(unixAddr, 0);
        addTearDown(() => server.close(force: true));

        String? capturedActCookie;
        String? capturedPresence;
        server.listen((req) async {
          if (req.uri.path == '/auth/check') {
            req.response.headers.add(
              'set-cookie',
              'intochat_uds_session=sealed-123; Path=/; HttpOnly',
            );
            req.response.headers.contentType = ContentType.json;
            req.response.write(jsonEncode({'authenticated': true}));
            await req.response.close();
            return;
          }
          if (req.uri.path == '/brains/owner/act') {
            capturedActCookie = req.headers.value('cookie');
            capturedPresence = req.headers.value('x-intochat-presence');
            req.response.headers.contentType = ContentType.json;
            req.response.write(jsonEncode({'delivered': true}));
            await req.response.close();
            return;
          }
          if (req.uri.path == '/brains/owner/journal/tail') {
            req.response.statusCode = HttpStatus.ok;
            req.response.headers.set('content-type', 'text/event-stream');
            req.response.bufferOutput = false;
            req.response.write(
              'event: journaled-signal\n'
              'data: {"signals":[{"seq":42,"publisher":"owner/app.ino/default","alias":"ViewChanged","at":"2026-12-13T10:00:00Z"}]}\n\n',
            );
            await req.response.flush();
            await req.response.close();
            return;
          }
          req.response.statusCode = HttpStatus.notFound;
          await req.response.close();
        });

        final udsUri = Uri(scheme: 'unix', path: sockPath);
        final uiClient = IntoChatOSUiClient(
          baseUri: udsUri,
          presenceToken: 'presence-uds-99',
        );
        addTearDown(uiClient.close);

        final authResp = await uiClient.jsonRequest('GET', '/auth/check');
        expect(authResp, {'authenticated': true});

        final actResp = await uiClient.jsonRequest(
          'POST',
          '/brains/owner/act',
          {'signal': 'desktop.open'},
        );
        expect(actResp, {'delivered': true});
        expect(capturedActCookie, contains('intochat_uds_session=sealed-123'));
        expect(capturedPresence, 'presence-uds-99');

        final rawHttp = createSessionHttpClient(baseUri: udsUri);
        addTearDown(rawHttp.close);
        final tail = JournalTailClient(baseUri: udsUri, httpClient: rawHttp);
        final batch = await tail.watch('owner', since: 0).first;
        expect(batch.single.seq, 42);
        expect(batch.single.alias, 'ViewChanged');
      });
    },
  );
}
