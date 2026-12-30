import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';

import 'package:intochat_os_flutter_shell/controls/inputs/ic_chat_composer.dart';
import 'package:intochat_os_flutter_shell/runtime/host/control_view_host.dart';
import 'package:intochat_os_flutter_shell/runtime/host/ic_view_host.dart';
import 'package:intochat_os_flutter_shell/runtime/host/screen_view_model.dart';
import 'package:intochat_os_flutter_shell/shell/neuron_window_screen.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';
import 'package:intochat_os_flutter_shell/wire/nodes/ui_node.dart';

void main() {
  Widget wrap(Widget child) => Directionality(
    textDirection: TextDirection.ltr,
    child: IcTheme(
      data: IcThemeData.fromBrightness(Brightness.light),
      child: child,
    ),
  );

  testWidgets(
    'ChatComposerUiNode opens file picker on attach, dispatches paths, and ignores cancel',
    (tester) async {
      final originalPicker = IcV8ViewHost.attachmentFilePicker;
      addTearDown(() => IcV8ViewHost.attachmentFilePicker = originalPicker);

      var pickedPaths = <String>['/tmp/roadmap-v2.pdf', '/tmp/metrics-q3.csv'];
      IcV8ViewHost.attachmentFilePicker = () async => pickedPaths;

      final dispatched = <UiCommand>[];
      final node = UiNode.parse({
        'kind': 'chatComposer',
        'key': 'composer:chat',
        'mode': 'idle',
        'attachments': ['/tmp/roadmap-v2.pdf', '/tmp/metrics-q3.csv'],
        'onAttach': {'target': '.', 'signal': 'chat.screen.attach-file'},
        'onRemoveAttachment': {
          'target': '.',
          'signal': 'chat.screen.remove-attachment',
        },
        'onSubmit': {'target': '.', 'signal': 'chat.screen.send'},
      });

      await tester.pumpWidget(
        wrap(
          SizedBox(
            width: 900,
            height: 220,
            child: IcViewHost(node: node, onDispatch: dispatched.add),
          ),
        ),
      );

      // Attachment chips display file names with remove buttons.
      expect(find.text('roadmap-v2.pdf'), findsOneWidget);
      expect(find.text('metrics-q3.csv'), findsOneWidget);

      // Clicking attach dispatches each picked path.
      await tester.tap(
        find.bySemanticsLabel(
          'Attach file or import meeting history (.ics, calendar.sqlite, plaud.sqlite)',
        ),
      );
      await tester.pumpAndSettle();

      expect(dispatched.length, 2);
      expect(dispatched[0].signal, 'chat.screen.attach-file');
      expect(dispatched[0].value, '/tmp/roadmap-v2.pdf');
      expect(dispatched[1].signal, 'chat.screen.attach-file');
      expect(dispatched[1].value, '/tmp/metrics-q3.csv');

      // Cancelling the file dialog dispatches nothing.
      dispatched.clear();
      pickedPaths = const [];
      await tester.tap(
        find.bySemanticsLabel(
          'Attach file or import meeting history (.ics, calendar.sqlite, plaud.sqlite)',
        ),
      );
      await tester.pumpAndSettle();
      expect(dispatched, isEmpty);

      // Clicking a chip remove button dispatches onRemoveAttachment with the full path.
      await tester.tap(find.bySemanticsLabel('Remove roadmap-v2.pdf'));
      await tester.pump();
      expect(dispatched.length, 1);
      expect(dispatched.single.signal, 'chat.screen.remove-attachment');
      expect(dispatched.single.value, '/tmp/roadmap-v2.pdf');
    },
  );

  testWidgets(
    'IcChatComposer shows dismissible inline voice error and resets mic to idle',
    (tester) async {
      var dismissed = false;
      await tester.pumpWidget(
        wrap(
          SizedBox(
            width: 820,
            height: 200,
            child: IcChatComposer(
              voiceError: "Couldn't access your microphone. Check microphone permissions and try again.",
              voiceActive: false,
              onVoice: () {},
              onDismissVoiceError: () => dismissed = true,
              onSubmit: (_) {},
            ),
          ),
        ),
      );

      expect(
        find.text(
          "Couldn't access your microphone. Check microphone permissions and try again.",
        ),
        findsOneWidget,
      );
      expect(find.bySemanticsLabel('Dictate prompt'), findsOneWidget);
      await tester.tap(find.text('Dismiss'));
      await tester.pump();
      expect(dismissed, isTrue);
    },
  );

  testWidgets(
    'NeuronWindowScreen renders full-viewport SplitPane under ModalOverlay without overflow',
    (tester) async {
      tester.view.physicalSize = const Size(1280, 800);
      tester.view.devicePixelRatio = 1.0;
      addTearDown(tester.view.reset);

      final repo = _FakeScreenRepository(
        PublishedScreenView.fromPublishedJson({
          'generation': 1,
          'view': {
            'title': 'IntoChat',
            'root': {
              'kind': 'column',
              'gap': 0,
              'children': [
                {
                  'kind': 'splitPane',
                  'ratio': 0.22,
                  'leadingExtent': 264,
                  'gap': 10,
                  'shellFrame': true,
                  'leading': {'kind': 'text', 'value': 'Sidebar'},
                  'trailing': {
                    'kind': 'dockPanel',
                    'key': 'dock:chat',
                    'center': {'kind': 'text', 'value': 'Timeline'},
                    'bottom': {
                      'kind': 'chatComposer',
                      'key': 'composer:chat',
                      'mode': 'idle',
                      'value': 'Summarize the key milestones.',
                      'draftRevision': 1,
                      'voiceStatus': 'Transcript ready to review',
                      'attachments': ['/tmp/roadmap-v2.pdf'],
                    },
                  },
                },
                {
                  'kind': 'modalOverlay',
                  'key': 'modal:delete-thread',
                  'title': 'Delete chat?',
                  'width': 400,
                  'onClose': {
                    'target': '.',
                    'signal': 'chat.screen.cancel-delete-thread',
                  },
                  'content': {
                    'kind': 'column',
                    'gap': 12,
                    'children': [
                      {
                        'kind': 'text',
                        'value': 'Permanently delete "Release Checklist"? This cannot be undone.',
                        'tone': 'muted',
                      },
                      {
                        'kind': 'row',
                        'gap': 8,
                        'justify': 'end',
                        'children': [
                          {
                            'kind': 'button',
                            'key': 'btn:cancel-delete-thread',
                            'label': 'Cancel',
                            'variant': 'secondary',
                            'command': {
                              'target': '.',
                              'signal': 'chat.screen.cancel-delete-thread',
                            },
                          },
                          {
                            'kind': 'button',
                            'key': 'btn:confirm-delete-thread',
                            'label': 'Delete chat',
                            'variant': 'dangerPrimary',
                            'command': {
                              'target': '.',
                              'signal': 'chat.screen.delete-thread',
                              'args': {'value': 't-release'},
                            },
                          },
                        ],
                      },
                    ],
                  },
                },
              ],
            },
          },
        }),
      );

      await tester.pumpWidget(
        wrap(
          SizedBox(
            width: 1280,
            height: 800,
            child: NeuronWindowScreen(appId: 'ino', repository: repo),
          ),
        ),
      );
      await tester.pumpAndSettle();

      expect(find.text('Delete chat?'), findsOneWidget);
      expect(
        find.text(
          'Permanently delete "Release Checklist"? This cannot be undone.',
        ),
        findsOneWidget,
      );
      expect(find.text('Transcript ready to review'), findsOneWidget);
      expect(find.text('roadmap-v2.pdf'), findsOneWidget);

      await tester.tap(find.text('Cancel'));
      await tester.pump();
      expect(
        repo.dispatched.any(
          (c) => c.signal == 'chat.screen.cancel-delete-thread',
        ),
        isTrue,
      );

      await tester.tap(find.text('Delete chat'));
      await tester.pump();
      expect(
        repo.dispatched.any(
          (c) =>
              c.signal == 'chat.screen.delete-thread' &&
              (c.args as Map?)?['value'] == 't-release',
        ),
        isTrue,
      );
    },
  );
}

final class _FakeScreenRepository implements ScreenRepository {
  _FakeScreenRepository(this._view);

  final PublishedScreenView _view;
  final List<UiCommand> dispatched = [];

  @override
  Future<PublishedScreenView> readScreen(String appId) async => _view;

  @override
  Future<PublishedScreenView> readChildScreen(
    String parentAppId,
    String childPath,
  ) async => _view;

  @override
  Future<void> dispatch(String appId, UiCommand command) async {
    dispatched.add(command);
  }
}
