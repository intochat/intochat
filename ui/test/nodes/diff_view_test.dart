import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

Future<List<Map<String, dynamic>>> _pumpDiff(
  WidgetTester tester, {
  required CodeDiffViewNode node,
  required Map<String, dynamic> props,
}) async {
  tester.view.physicalSize = const Size(1280, 900);
  tester.view.devicePixelRatio = 1;
  addTearDown(tester.view.resetPhysicalSize);
  addTearDown(tester.view.resetDevicePixelRatio);

  final sent = <Map<String, dynamic>>[];
  await tester.pumpWidget(
    MaterialApp(
      theme: UiTheme.intochat(Brightness.light),
      home: Scaffold(
        body: SingleChildScrollView(
          child: NodeRenderer.render(
            node,
            NodeContext(
              view: 'local/apps/review/view',
              generation: 1,
              actNeuron: 'local/apps/review',
              childPath: 'diff',
              childProps: props,
              send: (event) async {
                sent.add(event.toJson());
                return {'delivered': true};
              },
            ),
          ),
        ),
      ),
    ),
  );
  return sent;
}

void main() {
  testWidgets(
    'split mode pairs consecutive removed and added lines side-by-side with old/new gutter numbers',
    (tester) async {
      await _pumpDiff(
        tester,
        props: const {
          'title': 'PR Review',
          'splitMode': true,
          'isEnabled': true,
        },
        node: const CodeDiffViewNode(
          key: 'diff',
          reviewRound: 1,
          maxRounds: 3,
          verdict: DiffVerdict.pending,
          comments: [],
          files: [
            DiffFileEntry(
              path: 'src/Auth.cs',
              changeKind: DiffFileChangeKind.modified,
              additions: 2,
              deletions: 1,
              diagnostics: [],
              hunks: [
                DiffHunkEntry(
                  header: '@@ -10,3 +10,4 @@',
                  lines: [
                    DiffLineEntry(
                      kind: DiffLineKind.context,
                      text: 'bool Check(string t) {',
                      oldLine: 10,
                      newLine: 10,
                    ),
                    DiffLineEntry(
                      kind: DiffLineKind.removed,
                      text: 'return t.Length > 0;',
                      oldLine: 11,
                      newLine: null,
                    ),
                    DiffLineEntry(
                      kind: DiffLineKind.added,
                      text: 'if (string.IsNullOrWhiteSpace(t)) return false;',
                      oldLine: null,
                      newLine: 11,
                    ),
                    DiffLineEntry(
                      kind: DiffLineKind.added,
                      text: 'return t.Length >= 32;',
                      oldLine: null,
                      newLine: 12,
                    ),
                    DiffLineEntry(
                      kind: DiffLineKind.context,
                      text: '}',
                      oldLine: 12,
                      newLine: 13,
                    ),
                  ],
                ),
              ],
            ),
          ],
        ),
      );

      final removedTop = tester
          .getTopLeft(find.text('return t.Length > 0;'))
          .dy;
      final firstAddedTop = tester
          .getTopLeft(
            find.text('if (string.IsNullOrWhiteSpace(t)) return false;'),
          )
          .dy;
      final secondAddedTop = tester
          .getTopLeft(find.text('return t.Length >= 32;'))
          .dy;

      expect((removedTop - firstAddedTop).abs(), lessThan(2.0));
      expect(secondAddedTop, greaterThan(firstAddedTop));

      // Both old line 11 and new line 11 appear on the paired row, plus new line 12 and 13.
      expect(find.text('11'), findsNWidgets(2));
      expect(find.text('12'), findsNWidgets(2));
      expect(find.text('13'), findsOneWidget);
    },
  );

  testWidgets(
    'submitting an inline comment in split mode sends empty author so DiffNeuron stamps Context.Caller',
    (tester) async {
      final sent = await _pumpDiff(
        tester,
        props: const {
          'title': 'PR Review',
          'splitMode': true,
          'isEnabled': true,
        },
        node: const CodeDiffViewNode(
          key: 'diff',
          reviewRound: 1,
          maxRounds: 3,
          verdict: DiffVerdict.pending,
          comments: [],
          files: [
            DiffFileEntry(
              path: 'src/Auth.cs',
              changeKind: DiffFileChangeKind.modified,
              additions: 1,
              deletions: 1,
              diagnostics: [],
              hunks: [
                DiffHunkEntry(
                  header: '@@ -10,1 +10,1 @@',
                  lines: [
                    DiffLineEntry(
                      kind: DiffLineKind.removed,
                      text: 'oldLine();',
                      oldLine: 10,
                      newLine: null,
                    ),
                    DiffLineEntry(
                      kind: DiffLineKind.added,
                      text: 'newLine();',
                      oldLine: null,
                      newLine: 10,
                    ),
                  ],
                ),
              ],
            ),
          ],
        ),
      );

      await tester.tap(find.text('10').last);
      await tester.pumpAndSettle();

      await tester.enterText(find.byType(TextField), 'Looks good');
      await tester.tap(find.text('Comment'));
      await tester.pumpAndSettle();

      expect(sent, [
        {
          'kind': 'act',
          'neuron': 'local/apps/review',
          'target': 'diff',
          'signal': 'control.addInlineComment',
          'args': {
            'filePath': 'src/Auth.cs',
            'lineNumber': 10,
            'author': '',
            'body': 'Looks good',
          },
        },
      ]);
    },
  );
}
