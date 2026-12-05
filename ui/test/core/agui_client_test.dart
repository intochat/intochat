import 'dart:async';

import 'package:intochat_os_flutter_shell/core/agui/agui_client.dart';
import 'package:test/test.dart';

void main() {
  test('parseAguiSseLines decodes standard AG-UI lifecycle and text events', () async {
    final lines = Stream<String>.fromIterable([
      'data: {"type":"RUN_STARTED","threadId":"t1","runId":"r1"}',
      '',
      'data: {"type":"TEXT_MESSAGE_CONTENT","messageId":"m1","delta":"Hello "}',
      '',
      'data: {"type":"TEXT_MESSAGE_CONTENT","messageId":"m1","delta":"world"}',
      '',
      'data: {"type":"TOOL_CALL_START","toolCallId":"tc1","toolCallName":"approve"}',
      '',
      'data: {"type":"RUN_FINISHED","threadId":"t1","runId":"r1"}',
      '',
    ]);

    final events = await parseAguiSseLines(lines).toList();

    expect(events.map((e) => e.type), [
      AguiEventType.runStarted,
      AguiEventType.textMessageContent,
      AguiEventType.textMessageContent,
      AguiEventType.toolCallStart,
      AguiEventType.runFinished,
    ]);
    expect(
      events
          .where((e) => e.type == AguiEventType.textMessageContent)
          .map((e) => e.delta)
          .join(),
      'Hello world',
    );
    expect(events[3].toolCallName, 'approve');
  });
}
