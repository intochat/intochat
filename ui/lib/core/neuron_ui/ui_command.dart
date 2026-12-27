import 'package:flutter/foundation.dart';

@immutable
final class UiCommand {
  const UiCommand({
    required this.target,
    required this.signal,
    this.args,
    this.value,
  });

  final String target;
  final String signal;
  final Object? args;
  final String? value;

  UiCommand withValue(String nextValue) =>
      UiCommand(target: target, signal: signal, args: args, value: nextValue);

  UiCommand prefixed(String childKey) {
    final nextTarget = (target.isEmpty || target == '.')
        ? childKey
        : '$childKey/$target';
    return UiCommand(
      target: nextTarget,
      signal: signal,
      args: args,
      value: value,
    );
  }

  static UiCommand? fromJson(Object? raw) {
    if (raw is! Map) return null;
    final signal = raw['signal']?.toString() ?? '';
    if (signal.isEmpty) return null;
    return UiCommand(
      target: raw['target']?.toString() ?? '.',
      signal: signal,
      args: raw['args'],
    );
  }
}

@immutable
final class UiIntent {
  const UiIntent({required this.kind, this.arg});
  final String kind;
  final String? arg;

  static UiIntent? fromJson(Object? raw) {
    if (raw is! Map) return null;
    final kind = (raw['intentKind'] ?? raw['kind'])?.toString() ?? '';
    if (kind.isEmpty) return null;
    return UiIntent(kind: kind, arg: raw['arg']?.toString());
  }
}
