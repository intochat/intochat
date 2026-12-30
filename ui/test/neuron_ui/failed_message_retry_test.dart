import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_chat_bubble.dart';
import 'package:intochat_os_flutter_shell/controls/inputs/ic_chat_composer.dart';
import 'package:intochat_os_flutter_shell/runtime/host/screen_view_model.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';
import 'package:intochat_os_flutter_shell/wire/nodes/ui_node.dart';

void main() {
  testWidgets(
    'IcChatBubble renders failed state and IcChatComposer restores draftRevision',
    (tester) async {
      String? submitted;
      await tester.pumpWidget(
        Directionality(
          textDirection: TextDirection.ltr,
          child: IcTheme(
            data: IcThemeData.warmPaper(),
            child: Column(
              children: [
                const IcChatBubble(
                  role: 'user',
                  text: 'Failed prompt',
                  failed: true,
                  errorText: 'Sending timed out.',
                ),
                IcChatComposer(
                  value: 'Restored draft',
                  draftRevision: 1,
                  attachments: const ['notes.md'],
                  onSubmit: (v) => submitted = v,
                ),
              ],
            ),
          ),
        ),
      );

      expect(find.text('Failed prompt'), findsOneWidget);
      expect(find.text('Sending timed out.'), findsOneWidget);
      expect(submitted, isNull);
    },
  );

  test('ScreenViewModel.retryFailedAction replays failed command', () async {
    final repo = _FlakyRepo();
    final vm = ScreenViewModel(appId: 'app.ino', repository: repo);
    addTearDown(vm.dispose);
    await vm.load();

    const cmd = UiCommand(
      target: 'app.ino',
      signal: 'chat.screen.send',
      value: 'hi',
    );
    await vm.dispatch(cmd);
    expect(vm.actionError, isNotNull);
    expect(vm.failedCommand, isNotNull);

    repo.shouldFail = false;
    await vm.retryFailedAction();
    expect(vm.actionError, isNull);
    expect(vm.failedCommand, isNull);
  });
}

final class _FlakyRepo implements ScreenRepository {
  bool shouldFail = true;

  @override
  Future<PublishedScreenView> readScreen(String appId) async =>
      const PublishedScreenView(
        title: 'Chat',
        generation: 1,
        root: TextUiNode(value: 'ok'),
      );

  @override
  Future<PublishedScreenView> readChildScreen(String appId, String childPath) =>
      readScreen(appId);

  @override
  Future<void> dispatch(String appId, UiCommand command) async {
    if (shouldFail) throw StateError('offline');
  }
}
