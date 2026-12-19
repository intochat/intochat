typedef NeuronMethodCaller = Future<Map<String, dynamic>?> Function(
  String contract,
  String key,
  String method,
  List<Object?> arguments,
);
