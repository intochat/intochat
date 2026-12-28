import 'dart:async';
import 'dart:convert';

import 'package:grpc/grpc.dart' as grpc;
import 'package:grpc/grpc_connection_interface.dart' show ClientChannelBase;
import 'package:http/http.dart' as http;

import 'package:intochat_os_flutter_shell/wire/generated/neurons.pb.dart' as pb;
import 'package:intochat_os_flutter_shell/wire/generated/neurons.pbgrpc.dart'
    as rpc;
import 'package:intochat_os_flutter_shell/runtime/transport/grpc_web_io_channel.dart';

final class NeuronSignal {
  const NeuronSignal({
    required this.source,
    required this.type,
    required this.publisher,
    required this.sequence,
    required this.payload,
    required this.serverTimeMs,
  });

  final String source;
  final String type;
  final String publisher;
  final int sequence;
  final int serverTimeMs;
  final Map<String, dynamic> payload;

  factory NeuronSignal.fromEnvelope(pb.SignalEnvelope e) => NeuronSignal(
    source: e.source,
    type: e.type,
    publisher: e.publisher,
    sequence: e.sequence.toInt(),
    payload: e.payload.isEmpty
        ? const {}
        : jsonDecode(utf8.decode(e.payload)) as Map<String, dynamic>,
    serverTimeMs: e.serverTimeMs.toInt(),
  );
}

final class WatchSourceSpec {
  const WatchSourceSpec(this.contract, this.key, this.types);
  final String contract;
  final String key;
  final List<String> types;
}

abstract interface class NeuronLink {
  Future<Map<String, dynamic>?> call(
    String brainId,
    String contract,
    String key,
    String method,
    List<Object?> arguments,
  );
  Stream<NeuronSignal> watch(String brainId, List<WatchSourceSpec> sources);
  Future<void> shutdown();
}

final class NeuronChannel implements NeuronLink {
  NeuronChannel(
    Uri baseUri, {
    http.Client? httpClient,
    this.sessionHeaders,
    this.callTimeout = defaultCallTimeout,
  }) : _channel = HttpGrpcWebClientChannel(baseUri, httpClient: httpClient) {
    _client = rpc.NeuronsClient(_channel);
  }

  static const defaultCallTimeout = Duration(seconds: 30);
  static const _retryableReads = {
    'ReadHistoryAsync',
    'ReadPageAsync',
    'Read',
    'ReadChild',
    'Open',
    'ListScreensAsync',
    'ReadScreenAsync',
  };

  final Duration callTimeout;
  final ClientChannelBase _channel;
  final Map<String, String> Function()? sessionHeaders;
  late final rpc.NeuronsClient _client;

  grpc.CallOptions _options({bool unary = true}) => grpc.CallOptions(
    timeout: unary ? callTimeout : null,
    metadata: sessionHeaders?.call() ?? const {},
  );

  @override
  Future<Map<String, dynamic>?> call(
    String brainId,
    String contract,
    String key,
    String method,
    List<Object?> arguments,
  ) async {
    final req = pb.CallRequest(
      brainId: brainId,
      contract: contract,
      key: key,
      method: method,
      arguments: utf8.encode(jsonEncode(arguments)),
    );
    final isIdempotentRead = _retryableReads.contains(method);
    const backoffs = [Duration(milliseconds: 250), Duration(milliseconds: 600)];

    for (var attempt = 0; ; attempt++) {
      try {
        final reply = await _client.call(req, options: _options(unary: true));
        if (reply.result.isEmpty) return null;
        final decoded = jsonDecode(utf8.decode(reply.result));
        if (decoded is Map) return Map<String, dynamic>.from(decoded);
        return {'value': decoded};
      } on grpc.GrpcError catch (error) {
        final retryable =
            isIdempotentRead &&
            attempt < backoffs.length &&
            (error.code == grpc.StatusCode.deadlineExceeded ||
                error.code == grpc.StatusCode.unavailable);
        if (!retryable) rethrow;
        await Future<void>.delayed(backoffs[attempt]);
      }
    }
  }

  @override
  Stream<NeuronSignal> watch(String brainId, List<WatchSourceSpec> sources) {
    final req = pb.WatchRequest(
      brainId: brainId,
      sources: [
        for (final s in sources)
          pb.WatchSource(
            contract: s.contract,
            key: s.key,
            signalTypes: s.types,
          ),
      ],
    );
    return _client
        .watch(req, options: _options(unary: false))
        .map(NeuronSignal.fromEnvelope);
  }

  @override
  Future<void> shutdown() => _channel.shutdown();
}
