import 'dart:convert';
import 'dart:io';

import 'package:grpc/grpc.dart' as grpc;
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/src/generated/neurons.pbgrpc.dart'
    as rpc;
import 'package:test/test.dart';

final class _GrpcTestNeuronsService extends rpc.NeuronsServiceBase {
  final received = <Map<String, String>>[];
  final watches = <rpc.WatchRequest>[];
  Duration callDelay = Duration.zero;

  @override
  Future<rpc.CallReply> call(
    grpc.ServiceCall call,
    rpc.CallRequest request,
  ) async {
    received.add(Map<String, String>.from(call.clientMetadata ?? {}));
    if (callDelay > Duration.zero) {
      await Future<void>.delayed(callDelay);
    }
    return rpc.CallReply(result: utf8.encode('{}'));
  }

  @override
  Stream<rpc.SignalEnvelope> watch(
    grpc.ServiceCall call,
    rpc.WatchRequest request,
  ) async* {
    received.add(Map<String, String>.from(call.clientMetadata ?? {}));
    watches.add(request);
    yield rpc.SignalEnvelope();
  }

  @override
  Future<rpc.NeuronStateReply> readState(
    grpc.ServiceCall call,
    rpc.NeuronStateRequest request,
  ) async => rpc.NeuronStateReply();

  @override
  Stream<rpc.SignalEnvelope> follow(
    grpc.ServiceCall call,
    rpc.FollowRequest request,
  ) => const Stream.empty();

  @override
  Stream<rpc.BrainActivityFrameProto> streamBrainActivity(
    grpc.ServiceCall call,
    rpc.StreamBrainActivityRequest request,
  ) => const Stream.empty();

  @override
  Future<rpc.InspectBrainElementReply> inspectBrainElement(
    grpc.ServiceCall call,
    rpc.InspectBrainElementRequest request,
  ) async => rpc.InspectBrainElementReply();

  @override
  Future<rpc.SynapsesReply> getSynapses(
    grpc.ServiceCall call,
    rpc.BrainScopeRequest request,
  ) async => rpc.SynapsesReply();

  @override
  Future<rpc.SynapseProto> connectSynapse(
    grpc.ServiceCall call,
    rpc.ConnectSynapseRequest request,
  ) async => rpc.SynapseProto();

  @override
  Future<rpc.DisconnectSynapseReply> disconnectSynapse(
    grpc.ServiceCall call,
    rpc.DisconnectSynapseRequest request,
  ) async => rpc.DisconnectSynapseReply();

  @override
  Future<rpc.SendSignalReply> sendSignal(
    grpc.ServiceCall call,
    rpc.SendSignalRequest request,
  ) async => rpc.SendSignalReply();

  @override
  Future<rpc.BrainImpulseProto> askSignal(
    grpc.ServiceCall call,
    rpc.AskSignalRequest request,
  ) async => rpc.BrainImpulseProto();

  @override
  Stream<rpc.BrainImpulseProto> propagateSignal(
    grpc.ServiceCall call,
    rpc.SendSignalRequest request,
  ) => const Stream.empty();

  @override
  Future<rpc.LearnOutcomeReply> learnOutcome(
    grpc.ServiceCall call,
    rpc.LearnOutcomeRequest request,
  ) async => rpc.LearnOutcomeReply();
}

void main() {
  test('signedInNativeCallsAndWatchesCarryTheCurrentSessionCookie', () async {
    final service = _GrpcTestNeuronsService();
    final server = grpc.Server.create(services: [service]);
    await server.serve(address: InternetAddress.loopbackIPv4, port: 0);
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
    final channel = client.channel;
    await client.signIn('vlad', 'test-password');
    await channel.call('personal-brain', 'Contract', 'key', 'Read', []);
    await channel.watch('personal-brain', []).toList();
    expect(service.received.map((m) => m['cookie']), [
      'session=vlad-session',
      'session=vlad-session',
    ]);
    cookie = 'session=renewed-session';
    await client.readSession();
    await channel.call('personal-brain', 'Contract', 'key', 'Read', []);
    expect(service.received.last['cookie'], 'session=renewed-session');
  });

  test('anonymousAndBasicClientsKeepTheirExistingBehavior', () async {
    final service = _GrpcTestNeuronsService();
    final server = grpc.Server.create(services: [service]);
    await server.serve(address: InternetAddress.loopbackIPv4, port: 0);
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
      expect(service.received.last['cookie'], isNull);
      expect(
        service.received.last['authorization'],
        credentials?.authorizationHeader,
      );
    }
  });

  test("a screen's node watches ride one Watch call to the server", () async {
    final service = _GrpcTestNeuronsService();
    final server = grpc.Server.create(services: [service]);
    await server.serve(address: InternetAddress.loopbackIPv4, port: 0);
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
    expect(service.watches, hasLength(1));
    expect(service.watches.single.sources.map((s) => s.key), [
      'owner/apps/a/view',
      'owner/apps/b/view',
      'owner/apps/a',
    ]);
    for (final subscription in subscriptions) {
      await subscription.cancel();
    }
  });

  test('a call past its deadline fails with DEADLINE_EXCEEDED', () async {
    final service = _GrpcTestNeuronsService()
      ..callDelay = const Duration(seconds: 2);
    final server = grpc.Server.create(services: [service]);
    await server.serve(address: InternetAddress.loopbackIPv4, port: 0);
    addTearDown(server.shutdown);

    final channel = NeuronChannel(
      Uri.parse('http://127.0.0.1:${server.port}'),
      callTimeout: const Duration(milliseconds: 100),
    );
    addTearDown(channel.shutdown);
    await expectLater(
      channel.call('owner', 'Contract', 'key', 'Read', []),
      throwsA(
        isA<grpc.GrpcError>().having(
          (e) => e.code,
          'code',
          grpc.StatusCode.deadlineExceeded,
        ),
      ),
    );
  });
}
