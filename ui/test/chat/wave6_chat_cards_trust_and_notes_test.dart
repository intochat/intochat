import 'dart:convert';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';
import 'package:intochat_os_flutter_shell/src/chat/widgets/chat_trust_posture_badge.dart';
import 'package:intochat_os_flutter_shell/src/chat/widgets/interactive_chat_cards.dart';
import 'package:intochat_os_flutter_shell/workspace/notes/notes_recorder_window.dart';

Widget _wrap(Widget child) => MaterialApp(
  theme: ThemeData.light(),
  home: Scaffold(body: Center(child: child)),
);

void main() {
  group('ChatTrustPostureBadge', () {
    testWidgets('renders OwnerTrusted shield badge without room-only chip', (
      tester,
    ) async {
      await tester.pumpWidget(
        _wrap(
          const ChatTrustPostureBadge(
            trustPosture: 'OwnerTrusted',
            isInoThread: true,
            showInoRoomOnlyChip: true,
          ),
        ),
      );
      expect(
        find.byKey(const ValueKey('chat-trust-posture-badge')),
        findsOneWidget,
      );
      expect(find.text('OwnerTrusted'), findsOneWidget);
      expect(
        find.byKey(const ValueKey('chat-ino-room-only-badge')),
        findsNothing,
      );
    });

    testWidgets(
      'renders CrossBrainShared E2EE lock badge and @Ino Room only chip',
      (tester) async {
        await tester.pumpWidget(
          _wrap(
            const ChatTrustPostureBadge(
              trustPosture: 'CrossBrainShared',
              isInoThread: false,
              showInoRoomOnlyChip: true,
            ),
          ),
        );
        expect(
          find.byKey(const ValueKey('chat-trust-posture-badge')),
          findsOneWidget,
        );
        expect(find.text('CrossBrainShared · E2EE'), findsOneWidget);
        expect(
          find.byKey(const ValueKey('chat-ino-room-only-badge')),
          findsOneWidget,
        );
        expect(find.text('@Ino · Room only'), findsOneWidget);
      },
    );
  });

  group('Keyboard-docked interactive chat cards', () {
    testWidgets(
      'ChatApprovalCard edits pre-filled fields and approves via Enter',
      (tester) async {
        Map<String, String>? approved;
        var denied = false;
        await tester.pumpWidget(
          _wrap(
            ChatApprovalCard(
              title: 'Send Email',
              initialFields: const {'to': 'alice@example.com'},
              autofocus: true,
              onApprove: (fields) => approved = fields,
              onDeny: () => denied = true,
            ),
          ),
        );
        await tester.enterText(
          find.byKey(const ValueKey('chat-approval-field-to')),
          'bob@example.com',
        );
        await tester.testTextInput.receiveAction(TextInputAction.done);
        await tester.pump();
        expect(approved, {'to': 'bob@example.com'});
        expect(denied, isFalse);
      },
    );

    testWidgets(
      'ChatChoiceCard navigates with ArrowDown and selects via Enter',
      (tester) async {
        String? picked;
        await tester.pumpWidget(
          _wrap(
            ChatChoiceCard(
              title: 'Pick region',
              options: const ['us-east', 'eu-west'],
              autofocus: true,
              onSelect: (v) => picked = v,
            ),
          ),
        );
        await tester.sendKeyEvent(LogicalKeyboardKey.arrowDown);
        await tester.pump();
        await tester.sendKeyEvent(LogicalKeyboardKey.enter);
        await tester.pump();
        expect(picked, 'eu-west');
      },
    );

    testWidgets(
      'ChatCredentialRequestCard obscures input and never echoes secret',
      (tester) async {
        String? submitted;
        await tester.pumpWidget(
          _wrap(
            ChatCredentialRequestCard(
              title: 'API Token',
              autofocus: true,
              onSubmit: (v) => submitted = v,
            ),
          ),
        );
        final field = tester.widget<TextField>(
          find.byKey(const ValueKey('chat-credential-input')),
        );
        expect(field.obscureText, isTrue);

        await tester.enterText(
          find.byKey(const ValueKey('chat-credential-input')),
          'sk-super-secret-999',
        );
        await tester.tap(find.byKey(const ValueKey('chat-credential-submit')));
        await tester.pump();

        expect(submitted, 'sk-super-secret-999');
        expect(find.textContaining('sk-super-secret-999'), findsNothing);
        expect(
          find.byKey(const ValueKey('chat-credential-submitted')),
          findsOneWidget,
        );
      },
    );

    testWidgets('ChatAppInstallCard installs via Enter', (tester) async {
      var installed = false;
      await tester.pumpWidget(
        _wrap(
          ChatAppInstallCard(
            appName: 'Calendar Sync',
            autofocus: true,
            onInstall: () => installed = true,
          ),
        ),
      );
      await tester.sendKeyEvent(LogicalKeyboardKey.enter);
      await tester.pump();
      expect(installed, isTrue);
    });

    testWidgets('ChatChangePreviewCard applies via Enter', (tester) async {
      var applied = false;
      await tester.pumpWidget(
        _wrap(
          ChatChangePreviewCard(
            title: 'Patch config',
            diffLines: const ['- old', '+ new'],
            autofocus: true,
            onApply: () => applied = true,
          ),
        ),
      );
      await tester.sendKeyEvent(LogicalKeyboardKey.enter);
      await tester.pump();
      expect(applied, isTrue);
    });

    testWidgets(
      'ChatTablePreviewCard selects second row via ArrowDown + Enter',
      (tester) async {
        int? selectedRow;
        await tester.pumpWidget(
          _wrap(
            ChatTablePreviewCard(
              title: 'Tasks',
              columns: const ['ID', 'Name'],
              rows: const [
                ['1', 'Alpha'],
                ['2', 'Beta'],
              ],
              autofocus: true,
              onSelectRow: (i) => selectedRow = i,
            ),
          ),
        );
        await tester.sendKeyEvent(LogicalKeyboardKey.arrowDown);
        await tester.pump();
        await tester.sendKeyEvent(LogicalKeyboardKey.enter);
        await tester.pump();
        expect(selectedRow, 1);
      },
    );

    testWidgets('ChatChartCard selects second bar via ArrowDown + Enter', (
      tester,
    ) async {
      String? selectedBar;
      await tester.pumpWidget(
        _wrap(
          ChatChartCard(
            title: 'Latency',
            series: const {'Fast': 10, 'Slow': 40},
            unit: 'ms',
            autofocus: true,
            onSelectBar: (k) => selectedBar = k,
          ),
        ),
      );
      await tester.sendKeyEvent(LogicalKeyboardKey.arrowDown);
      await tester.pump();
      await tester.sendKeyEvent(LogicalKeyboardKey.enter);
      await tester.pump();
      expect(selectedBar, 'Slow');
    });

    test('buildInteractiveCardFromEmbed dispatches all 7 card types', () {
      for (final type in const [
        'approval',
        'choice',
        'credential',
        'app_install',
        'change_preview',
        'table_preview',
        'chart',
      ]) {
        final w = buildInteractiveCardFromEmbed(
          title: 'Card $type',
          payloadJson: jsonEncode({'cardType': type}),
        );
        expect(w, isNotNull, reason: 'Expected widget for $type');
      }
    });
  });

  group('Notes Recorder live ai.brain-memory', () {
    testWidgets('searches live ai.brain-memory SearchMemory on main key', (
      tester,
    ) async {
      final calls = <(String, String, String, List<Object?>)>[];
      final session = BrainSessionController(
        brainId: 'test-brain',
        callNeuron: (contract, key, method, args) async {
          calls.add((contract, key, method, args));
          return {
            'items': [
              {
                'ref': 'm1',
                'scope': 'owner',
                'kind': 'fact',
                'snippet': '[source:recorder] Architecture sync',
              },
            ],
          };
        },
      );

      await tester.pumpWidget(_wrap(NotesRecorderWindow(session: session)));

      await tester.enterText(
        find.byKey(const ValueKey('notes-memory-search-input')),
        'Architecture',
      );
      await tester.pump(const Duration(milliseconds: 220));
      await tester.pumpAndSettle();

      expect(calls, hasLength(1));
      expect(calls.first.$1, 'ai.brain-memory');
      expect(calls.first.$2, 'main');
      expect(calls.first.$3, 'SearchMemory');
      expect(calls.first.$4, ['Architecture', 8]);
      expect(find.byKey(const ValueKey('notes-memory-hit:m1')), findsOneWidget);
    });
  });
}
