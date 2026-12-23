typedef NeuronMethodCaller = Future<Map<String, dynamic>?> Function(
  String contract,
  String key,
  String method,
  List<Object?> arguments,
);

typedef BrainSignalSender = Future<String> Function(
  String signalName,
  Map<String, Object?> payload,
);

typedef BrainSignalAsker = Future<Map<String, dynamic>?> Function(
  String requestSignalName,
  Map<String, Object?> payload,
  String expectedReplySignalName,
);

