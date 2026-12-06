import 'package:flutter/foundation.dart';

/// Immutable value object representing a single tool invocation during a live Ino run.
@immutable
final class ToolCallState {
  const ToolCallState({
    required this.id,
    required this.name,
    this.args = '',
    this.result,
    this.completed = false,
  });

  final String id;
  final String name;
  final String args;
  final String? result;
  final bool completed;

  ToolCallState copyWith({String? args, String? result, bool? completed}) =>
      ToolCallState(
        id: id,
        name: name,
        args: args ?? this.args,
        result: result ?? this.result,
        completed: completed ?? this.completed,
      );
}

/// Sealed domain state for an active Ino turn in a chat thread.
@immutable
sealed class RunPhase {
  const RunPhase();

  bool get isBusy => this is RunThinking || this is RunStreaming;
}

final class RunIdle extends RunPhase {
  const RunIdle();
}

final class RunThinking extends RunPhase {
  const RunThinking({this.statusText});

  final String? statusText;
}

final class RunStreaming extends RunPhase {
  const RunStreaming({
    required this.text,
    this.toolCalls = const [],
    this.thinkingText = '',
  });

  final String text;
  final List<ToolCallState> toolCalls;
  final String thinkingText;
}

final class RunFailed extends RunPhase {
  const RunFailed(this.message);

  final String message;
}
