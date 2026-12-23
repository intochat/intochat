import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';

abstract interface class BrainTransport {
  bool get isLive;

  Future<UiNodePayload> readNode(String brainId, String kind, String name);

  Stream<void> watchNode(String brainId, String kind, String name);

  Stream<Map<String, dynamic>> watchSignal(
    String brainId,
    String contract,
    String key,
    String signal,
  );

  Future<Map<String, dynamic>?> callNeuron(
    String brainId,
    String contract,
    String key,
    String method,
    List<Object?> args,
  );

  Future<String> sendSignal(
    String brainId,
    String signalName,
    Map<String, Object?> payload,
  );

  Future<Map<String, dynamic>?> askSignal(
    String brainId,
    String requestSignalName,
    Map<String, Object?> payload,
    String expectedReplySignalName,
  );

  Future<Object?> sendAction(String brainId, UiAction action);

  Future<void> requestApp(
    String brainId,
    String app,
    String operation,
    String input,
  );

  Future<DesktopShellProjection> readDesktopProjection(String brainId);
}

final class ClientBrainTransport implements BrainTransport {
  const ClientBrainTransport(this.client);

  final IntoChatOSUiClient client;

  @override
  bool get isLive => client.grpcLive;

  @override
  Future<UiNodePayload> readNode(String brainId, String kind, String name) =>
      client.readNode(brainId, kind, name);

  @override
  Stream<void> watchNode(String brainId, String kind, String name) =>
      client.grpcLive
      ? client.watchNode(brainId, kind, name).map((_) {})
      : const Stream.empty();

  @override
  Stream<Map<String, dynamic>> watchSignal(
    String brainId,
    String contract,
    String key,
    String signal,
  ) {
    if (!client.grpcLive) return const Stream.empty();
    final scopedKey = key.startsWith('$brainId/') ? key : '$brainId/$key';
    return client
        .watches(brainId)
        .watch(WatchSourceSpec(contract, scopedKey, [signal]))
        .map((s) => s.payload);
  }

  @override
  Future<Map<String, dynamic>?> callNeuron(
    String brainId,
    String contract,
    String key,
    String method,
    List<Object?> args,
  ) {
    final scopedKey = key.startsWith('$brainId/') ? key : '$brainId/$key';
    return client.channel.call(brainId, contract, scopedKey, method, args);
  }

  @override
  Future<String> sendSignal(
    String brainId,
    String signalName,
    Map<String, Object?> payload,
  ) => client.channel.sendSignal(brainId, signalName, payload);

  @override
  Future<Map<String, dynamic>?> askSignal(
    String brainId,
    String requestSignalName,
    Map<String, Object?> payload,
    String expectedReplySignalName,
  ) => client.channel.askSignal(
    brainId,
    requestSignalName,
    payload,
    expectedReplySignalName,
  );

  @override
  Future<Object?> sendAction(String brainId, UiAction action) =>
      client.uiEvent(brainId, action);

  @override
  Future<void> requestApp(
    String brainId,
    String app,
    String operation,
    String input,
  ) => client.requestApp(brainId, app, operation, input);

  @override
  Future<DesktopShellProjection> readDesktopProjection(String brainId) =>
      client.readDesktopProjection(brainId);
}
