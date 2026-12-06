import 'dart:async';

import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/core/agui/agui_client.dart';
import 'package:intochat_os_flutter_shell/workspace/chat/domain/active_run.dart';
import 'package:intochat_os_flutter_shell/workspace/chat/thread_run_controller.dart';

final class _FakeAguiRunner implements AguiRunner {
  StreamController<AguiEvent>? controller;

  @override
  Stream<AguiEvent> run({
    required String threadId,
    required String runId,
    required String content,
    Map<String, String>? headers,
  }) {
    controller = StreamController<AguiEvent>();
    return controller!.stream;
  }
}

void main() {
  test('ThreadRunController transitions Idle -> Thinking -> ToolCall -> Streaming -> Idle', () async {
    final runner = _FakeAguiRunner();
    var finishedCount = 0;
    final ctrl = ThreadRunController(
      agui: runner,
      onRunFinished: () async {
        finishedCount++;
      },
    );

    expect(ctrl.phase, isA<RunIdle>());
    expect(ctrl.isBusy, isFalse);

    ctrl.startTurn(threadId: 'main', text: 'Hey');
    expect(ctrl.phase, isA<RunThinking>());
    expect(ctrl.isBusy, isTrue);

    runner.controller!.add(
      const AguiEvent(
        type: AguiEventType.runStarted,
        raw: {'type': 'RUN_STARTED'},
      ),
    );
    await Future<void>.delayed(Duration.zero);
    expect(ctrl.phase, isA<RunThinking>());

    runner.controller!.add(
      const AguiEvent(
        type: AguiEventType.toolCallStart,
        raw: {
          'type': 'TOOL_CALL_START',
          'toolCallId': 'tc-1',
          'toolCallName': 'search_files',
        },
      ),
    );
    await Future<void>.delayed(Duration.zero);
    expect(ctrl.phase, isA<RunStreaming>());
    expect(ctrl.toolCalls, hasLength(1));
    expect(ctrl.toolCalls.first.name, 'search_files');
    expect(ctrl.toolCalls.first.completed, isFalse);

    runner.controller!.add(
      const AguiEvent(
        type: AguiEventType.toolCallEnd,
        raw: {'type': 'TOOL_CALL_END', 'toolCallId': 'tc-1'},
      ),
    );
    runner.controller!.add(
      const AguiEvent(
        type: AguiEventType.textMessageContent,
        raw: {'type': 'TEXT_MESSAGE_CONTENT', 'delta': 'Hello '},
      ),
    );
    runner.controller!.add(
      const AguiEvent(
        type: AguiEventType.textMessageContent,
        raw: {'type': 'TEXT_MESSAGE_CONTENT', 'delta': 'world!'},
      ),
    );
    await Future<void>.delayed(Duration.zero);
    expect(ctrl.toolCalls.first.completed, isTrue);
    expect(ctrl.streamingText, 'Hello world!');

    runner.controller!.add(
      const AguiEvent(
        type: AguiEventType.runFinished,
        raw: {'type': 'RUN_FINISHED'},
      ),
    );
    await Future<void>.delayed(Duration.zero);
    expect(ctrl.phase, isA<RunIdle>());
    expect(ctrl.isBusy, isFalse);
    expect(finishedCount, 1);

    await runner.controller!.close();
    ctrl.dispose();
  });

  test('ThreadRunController surfaces RunFailed on RUN_ERROR', () async {
    final runner = _FakeAguiRunner();
    final ctrl = ThreadRunController(agui: runner, onRunFinished: () async {});

    ctrl.startTurn(threadId: 'main', text: 'Hey');
    runner.controller!.add(
      const AguiEvent(
        type: AguiEventType.runError,
        raw: {'type': 'RUN_ERROR', 'message': 'Model unavailable'},
      ),
    );
    await Future<void>.delayed(Duration.zero);

    expect(ctrl.phase, isA<RunFailed>());
    expect((ctrl.phase as RunFailed).message, 'Model unavailable');

    await runner.controller!.close();
    ctrl.dispose();
  });
}
