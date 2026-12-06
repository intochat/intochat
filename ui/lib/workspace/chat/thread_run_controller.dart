import 'dart:async';

import 'package:flutter/foundation.dart';

import '../../../core/agui/agui_client.dart';
import 'domain/active_run.dart';

/// Focused ViewModel for a single live Ino turn over AG-UI SSE (`/agui/ino`).
///
/// Owns the [RunPhase] state machine (`RunIdle` -> `RunThinking` -> `RunStreaming` -> `RunIdle`/`RunFailed`)
/// so [ChatWorkspaceController] stays focused on thread/shelf coordination.
final class ThreadRunController extends ChangeNotifier {
  ThreadRunController({required this.agui, required this.onRunFinished});

  final AguiRunner agui;
  final Future<void> Function() onRunFinished;

  RunPhase _phase = const RunIdle();
  String? _activeThreadId;
  StreamSubscription<AguiEvent>? _sub;
  bool _disposed = false;

  RunPhase get phase => _phase;
  bool get isBusy => _phase.isBusy;
  String? get activeThreadId => _activeThreadId;

  String get streamingText => switch (_phase) {
    RunStreaming(:final text) => text,
    _ => '',
  };

  List<ToolCallState> get toolCalls => switch (_phase) {
    RunStreaming(:final toolCalls) => toolCalls,
    _ => const [],
  };

  /// Starts a new live AG-UI turn for [threadId] with user [text].
  void startTurn({required String threadId, required String text}) {
    if (_disposed) return;
    unawaited(_sub?.cancel());
    _sub = null;

    _activeThreadId = threadId;
    _phase = const RunThinking();
    _notify();

    var textBuffer = '';
    var thinkingBuffer = '';
    final tools = <String, ToolCallState>{};
    var finished = false;

    void emitStreaming() {
      _phase = RunStreaming(
        text: textBuffer,
        toolCalls: List<ToolCallState>.unmodifiable(tools.values),
        thinkingText: thinkingBuffer,
      );
      _notify();
    }

    final runId = 'run-${DateTime.now().microsecondsSinceEpoch}';
    _sub = agui
        .run(threadId: threadId, runId: runId, content: text)
        .listen(
          (event) {
            if (_disposed || _activeThreadId != threadId) return;
            switch (event.type) {
              case AguiEventType.runStarted:
                if (_phase is! RunStreaming) {
                  _phase = const RunThinking();
                  _notify();
                }
              case AguiEventType.stepStarted:
                if (textBuffer.isEmpty && tools.isEmpty) {
                  _phase = RunThinking(statusText: event.stepName);
                  _notify();
                }
              case AguiEventType.thinkingStart:
                if (textBuffer.isEmpty && tools.isEmpty) {
                  _phase = const RunThinking();
                  _notify();
                }
              case AguiEventType.thinkingTextMessageContent:
                final delta = event.delta ?? '';
                if (delta.isNotEmpty) {
                  thinkingBuffer += delta;
                  emitStreaming();
                }
              case AguiEventType.toolCallStart:
                final id = event.toolCallId ?? 'tool-${tools.length}';
                tools[id] = ToolCallState(
                  id: id,
                  name: event.toolCallName ?? 'tool',
                );
                emitStreaming();
              case AguiEventType.toolCallArgs:
                final id = event.toolCallId;
                if (id != null && tools.containsKey(id)) {
                  final prev = tools[id]!;
                  tools[id] = prev.copyWith(
                    args: prev.args + (event.delta ?? ''),
                  );
                  emitStreaming();
                }
              case AguiEventType.toolCallEnd:
                final id = event.toolCallId;
                if (id != null && tools.containsKey(id)) {
                  tools[id] = tools[id]!.copyWith(completed: true);
                  emitStreaming();
                }
              case AguiEventType.toolCallResult:
                final id = event.toolCallId;
                if (id != null && tools.containsKey(id)) {
                  tools[id] = tools[id]!.copyWith(
                    result: event.content ?? event.delta,
                    completed: true,
                  );
                  emitStreaming();
                }
              case AguiEventType.textMessageContent:
                final delta = event.delta ?? '';
                if (delta.isNotEmpty) {
                  textBuffer += delta;
                  emitStreaming();
                }
              case AguiEventType.runFinished:
                finished = true;
                _phase = const RunIdle();
                _notify();
                unawaited(onRunFinished());
              case AguiEventType.runError:
                finished = true;
                _phase = RunFailed(
                  event.errorMessage ?? 'Ino could not complete this reply.',
                );
                _notify();
              case AguiEventType.stepFinished:
              case AguiEventType.thinkingEnd:
              case AguiEventType.textMessageStart:
              case AguiEventType.textMessageEnd:
              case AguiEventType.stateSnapshot:
              case AguiEventType.stateDelta:
              case AguiEventType.unknown:
                break;
            }
          },
          onError: (Object error) {
            if (_disposed || _activeThreadId != threadId) return;
            finished = true;
            _phase = RunFailed('$error');
            _notify();
          },
          onDone: () {
            if (_disposed || _activeThreadId != threadId || finished) return;
            _phase = const RunIdle();
            _notify();
            unawaited(onRunFinished());
          },
          cancelOnError: true,
        );
  }

  /// Cancels any active SSE stream and resets to [RunIdle].
  void reset() {
    unawaited(_sub?.cancel());
    _sub = null;
    _activeThreadId = null;
    if (_phase is! RunIdle) {
      _phase = const RunIdle();
      _notify();
    }
  }

  void _notify() {
    if (!_disposed) notifyListeners();
  }

  @override
  void dispose() {
    _disposed = true;
    unawaited(_sub?.cancel());
    _sub = null;
    super.dispose();
  }
}
