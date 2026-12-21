import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';
import 'package:intochat_os_flutter_shell/workspace/notes/notes_recorder_window.dart';

Widget _wrapNotes(Widget child) => MaterialApp(
  home: UiSeedThemeScope(
    seeds: UiThemeSeeds.warmPaper,
    child: Scaffold(body: child),
  ),
);

Future<void> _testShortDictationDrop(WidgetTester tester) async {
  var savedCalls = 0;
  String? droppedText;
  await tester.pumpWidget(
    _wrapNotes(
      NotesRecorderWindow(
        onSaveToMemory: (_, _, _) async => savedCalls++,
        onDictationDrop: (text) => droppedText = text,
      ),
    ),
  );
  await tester.tap(find.byKey(const ValueKey('notes-record-button')));
  await tester.pump(const Duration(seconds: 5));
  await tester.tap(find.byKey(const ValueKey('notes-record-button')));
  await tester.pump();
  expect(savedCalls, 0);
  expect(droppedText, isNotNull);
  expect(
    find.descendant(
      of: find.byKey(const ValueKey('notes-recording-status')),
      matching: find.textContaining('One-off dictation'),
    ),
    findsOneWidget,
  );
  await tester.tap(find.byKey(const ValueKey('notes-promote-memory-button')));
  await tester.pump();
  expect(savedCalls, 1);
}

Future<void> _testLongRecordingAutoSaves(WidgetTester tester) async {
  Duration? savedDuration;
  await tester.pumpWidget(
    _wrapNotes(
      NotesRecorderWindow(
        onSaveToMemory: (_, _, duration) async => savedDuration = duration,
      ),
    ),
  );
  await tester.tap(find.byKey(const ValueKey('notes-record-button')));
  await tester.pump(const Duration(seconds: 21));
  await tester.tap(find.byKey(const ValueKey('notes-record-button')));
  await tester.pump();
  expect(savedDuration, const Duration(seconds: 21));
  expect(find.textContaining('Saved to Memory'), findsOneWidget);
}

Future<void> _testMemorySearchAndInsert(WidgetTester tester) async {
  await tester.pumpWidget(
    _wrapNotes(
      NotesRecorderWindow(
        onSearchMemory: (q) async => [
          MemorySearchHitItem(
            refId: 'mem-1',
            scope: 'owner',
            kind: 'fact',
            snippet: 'Sprint planning moved to Tuesday for $q',
          ),
        ],
      ),
    ),
  );
  await tester.enterText(
    find.byKey(const ValueKey('notes-memory-search-input')),
    'sprint',
  );
  await tester.pump(const Duration(milliseconds: 220));
  await tester.pump();
  expect(find.byKey(const ValueKey('notes-memory-results')), findsOneWidget);
  expect(find.byKey(const ValueKey('notes-memory-hit:mem-1')), findsOneWidget);
  await tester.tap(find.byKey(const ValueKey('notes-memory-hit:mem-1')));
  await tester.pump();
  expect(find.textContaining('Sprint planning moved to Tuesday'), findsWidgets);
}

void main() {
  testWidgets(
    'drops <20s dictation without auto-save and allows promote',
    _testShortDictationDrop,
  );
  testWidgets(
    'auto-saves >20s recordings to Memory',
    _testLongRecordingAutoSaves,
  );
  testWidgets(
    'searches Memory and inserts selected snippet',
    _testMemorySearchAndInsert,
  );
}
