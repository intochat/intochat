import 'dart:ui' show SemanticsAction, Tristate;

import 'package:flutter/semantics.dart';
import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/controls.dart';
import 'package:intochat_os_flutter_shell/shell/ic_root_app.dart';
import 'package:intochat_os_flutter_shell/theme.dart';
import 'package:naked_ui/naked_ui.dart';

Widget _appHarness(Widget child) => IcRootApp(
  themeOverride: IcThemeData.warmPaper(),
  home: Center(child: SizedBox(width: 420, child: child)),
);

SemanticsOwner _semanticsOwner(WidgetTester tester) =>
    tester.renderObject(find.byType(IcRootApp)).owner!.semanticsOwner!;

List<SemanticsNode> _collectSemanticsNodes(SemanticsNode root) {
  final nodes = <SemanticsNode>[];
  void visit(SemanticsNode node) {
    nodes.add(node);
    node.visitChildren((child) {
      visit(child);
      return true;
    });
  }

  visit(root);
  return nodes;
}

void main() {
  group('IcFormField', () {
    testWidgets(
      'renders label, helper, and announces non-empty error in a live region',
      (tester) async {
        final semantics = tester.ensureSemantics();
        try {
          String? error;
          late StateSetter setFieldState;

          await tester.pumpWidget(
            _appHarness(
              StatefulBuilder(
                builder: (_, setState) {
                  setFieldState = setState;
                  return IcFormField(
                    label: 'API Key',
                    helper: 'Stored in PIN-Vault',
                    error: error,
                    child: const Text('Input slot'),
                  );
                },
              ),
            ),
          );
          await tester.pump();

          expect(find.text('API Key'), findsOneWidget);
          expect(find.text('Stored in PIN-Vault'), findsOneWidget);
          expect(find.byType(IcLiveStatus), findsNothing);

          setFieldState(() => error = 'Key is required');
          await tester.pump();

          expect(find.text('Key is required'), findsOneWidget);
          expect(find.text('Stored in PIN-Vault'), findsNothing);
          expect(
            tester
                .getSemantics(find.byType(IcLiveStatus))
                .flagsCollection
                .isLiveRegion,
            isTrue,
          );
        } finally {
          semantics.dispose();
        }
      },
    );
  });

  group('IcPinInput accessibility', () {
    testWidgets(
      'masked PIN sets EditableText.obscureText, marks semantics obscured, excludes raw digits, and exposes live error region',
      (tester) async {
        final semantics = tester.ensureSemantics();
        try {
          await tester.pumpWidget(
            _appHarness(
              const IcPinInput(
                label: 'Vault PIN',
                semanticsId: 'vault.pin',
                value: '482913',
                masked: true,
                error: 'Incorrect PIN',
              ),
            ),
          );
          await tester.pump();

          final editable = tester.widget<EditableText>(
            find.byType(EditableText),
          );
          expect(editable.obscureText, isTrue);

          final root = _semanticsOwner(tester).rootSemanticsNode!;
          final nodes = _collectSemanticsNodes(root);

          final textFieldNodes = nodes
              .where((n) => n.flagsCollection.isTextField)
              .toList();
          expect(textFieldNodes, isNotEmpty);

          final pinField = textFieldNodes.firstWhere(
            (n) => n.label.contains('Vault PIN'),
          );
          expect(pinField.flagsCollection.isObscured, isTrue);
          expect(pinField.identifier, 'vault.pin');

          // Ensure raw PIN digits do not leak anywhere in the semantics tree.
          for (final node in nodes) {
            expect(node.label, isNot(contains('482913')));
            expect(node.value, isNot(contains('482913')));
            for (final digit in ['4', '8', '2', '9', '1', '3']) {
              expect(node.label, isNot(equals(digit)));
              expect(node.value, isNot(equals(digit)));
            }
          }

          // Error text is announced in a live region.
          final liveNodes = nodes
              .where((n) => n.flagsCollection.isLiveRegion)
              .toList();
          expect(liveNodes, isNotEmpty);
          expect(
            liveNodes.any((n) => n.label.contains('Incorrect PIN')),
            isTrue,
          );
        } finally {
          semantics.dispose();
        }
      },
    );
  });

  group('IcTextBox accessibility', () {
    testWidgets(
      'secret text box scopes textField semantics and exposes independent labeled reveal toggle button and live error',
      (tester) async {
        final semantics = tester.ensureSemantics();
        try {
          await tester.pumpWidget(
            _appHarness(
              const IcTextBox(
                label: 'OpenAI Key',
                semanticsId: 'openai.key',
                kind: IcTextBoxKind.secret,
                value: 'sk-secret-1234',
                revealable: true,
                error: 'Invalid key format',
              ),
            ),
          );
          await tester.pump();

          final root = _semanticsOwner(tester).rootSemanticsNode!;
          var nodes = _collectSemanticsNodes(root);

          final fieldNode = nodes.firstWhere(
            (n) =>
                n.flagsCollection.isTextField && n.label.contains('OpenAI Key'),
          );
          expect(fieldNode.flagsCollection.isObscured, isTrue);
          expect(fieldNode.identifier, 'openai.key');

          // Reveal toggle is a separate sibling button node, not merged into the textField.
          final revealFinder = find.descendant(
            of: find.byType(IcTextBox),
            matching: find.byType(NakedButton),
          );
          expect(revealFinder, findsOneWidget);
          final showNode = tester.getSemantics(revealFinder);
          expect(showNode.id, isNot(equals(fieldNode.id)));
          expect(showNode.flagsCollection.isButton, isTrue);
          expect(showNode.label, 'Show secret');
          expect(showNode.flagsCollection.isToggled, Tristate.isFalse);

          // Live error region is present.
          expect(
            nodes.any(
              (n) =>
                  n.flagsCollection.isLiveRegion &&
                  n.label.contains('Invalid key format'),
            ),
            isTrue,
          );

          // Pressing the reveal toggle updates label, toggled state, and obscured state.
          await tester.tap(revealFinder);
          await tester.pump();

          nodes = _collectSemanticsNodes(root);
          final updatedField = nodes.firstWhere(
            (n) =>
                n.flagsCollection.isTextField && n.label.contains('OpenAI Key'),
          );
          expect(updatedField.flagsCollection.isObscured, isFalse);

          final hideNode = tester.getSemantics(revealFinder);
          expect(hideNode.label, 'Hide secret');
          expect(hideNode.flagsCollection.isToggled, Tristate.isTrue);
        } finally {
          semantics.dispose();
        }
      },
    );
  });

  group('IcChatComposer accessibility', () {
    testWidgets(
      'exposes multiline textField semantics with label defaulting to placeholder and excludes placeholder text',
      (tester) async {
        final semantics = tester.ensureSemantics();
        try {
          await tester.pumpWidget(
            _appHarness(
              IcChatComposer(placeholder: 'Ask anything…', onSubmit: (_) {}),
            ),
          );
          await tester.pump();

          final root = _semanticsOwner(tester).rootSemanticsNode!;
          final nodes = _collectSemanticsNodes(root);

          final matchingLabelNodes = nodes
              .where((n) => n.label == 'Ask anything…')
              .toList();
          expect(matchingLabelNodes, hasLength(1));
          expect(matchingLabelNodes.single.flagsCollection.isTextField, isTrue);
          expect(matchingLabelNodes.single.flagsCollection.isMultiline, isTrue);
        } finally {
          semantics.dispose();
        }
      },
    );
  });

  group('IcTagInput accessibility', () {
    testWidgets(
      'exposes labeled textField semantics, excludes placeholder, and labels every tag remove button',
      (tester) async {
        final semantics = tester.ensureSemantics();
        try {
          var tags = ['orleans', 'net11'];
          late StateSetter setTagsState;

          await tester.pumpWidget(
            _appHarness(
              StatefulBuilder(
                builder: (_, setState) {
                  setTagsState = setState;
                  return IcTagInput(
                    label: 'Topics',
                    tags: tags,
                    placeholder: 'Add topic...',
                    onChanged: (next) => setTagsState(() => tags = next),
                  );
                },
              ),
            ),
          );
          await tester.pump();

          final root = _semanticsOwner(tester).rootSemanticsNode!;
          final nodes = _collectSemanticsNodes(root);

          final textFieldNode = nodes.firstWhere(
            (n) => n.flagsCollection.isTextField,
          );
          expect(textFieldNode.label, contains('Topics'));

          // Placeholder text is excluded from semantics.
          expect(nodes.where((n) => n.label == 'Add topic...'), isEmpty);

          // Every tag removal button has 'Remove tag <name>'.
          expect(
            nodes.any(
              (n) =>
                  n.flagsCollection.isButton && n.label == 'Remove tag orleans',
            ),
            isTrue,
          );
          expect(
            nodes.any(
              (n) =>
                  n.flagsCollection.isButton && n.label == 'Remove tag net11',
            ),
            isTrue,
          );

          await tester.tap(find.bySemanticsLabel('Remove tag orleans'));
          await tester.pump();
          expect(tags, ['net11']);
        } finally {
          semantics.dispose();
        }
      },
    );
  });

  group('IcSlider keyboard and semantics', () {
    testWidgets(
      'responds to Arrow, PageUp, PageDown, Home, End keys and exposes slider semantics actions',
      (tester) async {
        final semantics = tester.ensureSemantics();
        try {
          var value = 50.0;
          late StateSetter setSliderState;

          await tester.pumpWidget(
            _appHarness(
              StatefulBuilder(
                builder: (_, setState) {
                  setSliderState = setState;
                  return IcSlider(
                    label: 'Volume',
                    semanticsId: 'audio.volume',
                    value: value,
                    min: 0,
                    max: 100,
                    step: 1,
                    onChanged: (v) => setSliderState(() => value = v),
                  );
                },
              ),
            ),
          );
          await tester.pump();

          // Focus slider via Tab.
          await tester.sendKeyEvent(LogicalKeyboardKey.tab);
          await tester.pump();

          await tester.sendKeyEvent(LogicalKeyboardKey.arrowRight);
          await tester.pump();
          expect(value, 51.0);

          await tester.sendKeyEvent(LogicalKeyboardKey.arrowUp);
          await tester.pump();
          expect(value, 52.0);

          await tester.sendKeyEvent(LogicalKeyboardKey.arrowLeft);
          await tester.pump();
          expect(value, 51.0);

          await tester.sendKeyEvent(LogicalKeyboardKey.arrowDown);
          await tester.pump();
          expect(value, 50.0);

          await tester.sendKeyEvent(LogicalKeyboardKey.pageUp);
          await tester.pump();
          expect(value, 60.0);

          await tester.sendKeyEvent(LogicalKeyboardKey.pageDown);
          await tester.pump();
          expect(value, 50.0);

          await tester.sendKeyEvent(LogicalKeyboardKey.home);
          await tester.pump();
          expect(value, 0.0);

          await tester.sendKeyEvent(LogicalKeyboardKey.end);
          await tester.pump();
          expect(value, 100.0);

          // Verify semantics increase / decrease actions.
          setSliderState(() => value = 50.0);
          await tester.pump();

          final owner = _semanticsOwner(tester);
          final sliderNode = _collectSemanticsNodes(owner.rootSemanticsNode!)
              .firstWhere((n) => n.flagsCollection.isSlider);
          expect(sliderNode.label, 'Volume');
          expect(sliderNode.value, '50');
          expect(sliderNode.increasedValue, '51');
          expect(sliderNode.decreasedValue, '49');
          expect(
            sliderNode.getSemanticsData().hasAction(SemanticsAction.increase),
            isTrue,
          );
          expect(
            sliderNode.getSemanticsData().hasAction(SemanticsAction.decrease),
            isTrue,
          );

          owner.performAction(sliderNode.id, SemanticsAction.increase);
          await tester.pump();
          expect(value, 51.0);

          owner.performAction(sliderNode.id, SemanticsAction.decrease);
          await tester.pump();
          expect(value, 50.0);
        } finally {
          semantics.dispose();
        }
      },
    );
  });

  group('IcRangeSlider keyboard and semantics', () {
    testWidgets(
      'exposes two focusable thumbs with slider semantics, keyboard navigation, and start <= end clamping',
      (tester) async {
        final semantics = tester.ensureSemantics();
        try {
          var range = (20.0, 80.0);
          late StateSetter setRangeState;

          await tester.pumpWidget(
            _appHarness(
              StatefulBuilder(
                builder: (_, setState) {
                  setRangeState = setState;
                  return IcRangeSlider(
                    label: 'Budget',
                    semanticsId: 'budget.range',
                    start: range.$1,
                    end: range.$2,
                    min: 0,
                    max: 100,
                    step: 1,
                    prefix: r'$',
                    onChanged: (next) => setRangeState(() => range = next),
                  );
                },
              ),
            ),
          );
          await tester.pump();

          final owner = _semanticsOwner(tester);
          final sliderNodes = _collectSemanticsNodes(owner.rootSemanticsNode!)
              .where((n) => n.flagsCollection.isSlider)
              .toList();
          expect(sliderNodes, hasLength(2));

          final startNode = sliderNodes.firstWhere(
            (n) => n.label == 'Budget start',
          );
          final endNode = sliderNodes.firstWhere(
            (n) => n.label == 'Budget end',
          );
          expect(startNode.value, r'$20');
          expect(startNode.increasedValue, r'$21');
          expect(startNode.decreasedValue, r'$19');
          expect(
            startNode.getSemanticsData().hasAction(SemanticsAction.increase),
            isTrue,
          );
          expect(
            startNode.getSemanticsData().hasAction(SemanticsAction.decrease),
            isTrue,
          );

          expect(endNode.value, r'$80');
          expect(endNode.increasedValue, r'$81');
          expect(endNode.decreasedValue, r'$79');
          expect(
            endNode.getSemanticsData().hasAction(SemanticsAction.increase),
            isTrue,
          );
          expect(
            endNode.getSemanticsData().hasAction(SemanticsAction.decrease),
            isTrue,
          );

          // Focus start thumb via Tab and test all 8 keys.
          await tester.sendKeyEvent(LogicalKeyboardKey.tab);
          await tester.pump();

          await tester.sendKeyEvent(LogicalKeyboardKey.arrowRight);
          await tester.pump();
          expect(range, (21.0, 80.0));

          await tester.sendKeyEvent(LogicalKeyboardKey.arrowUp);
          await tester.pump();
          expect(range, (22.0, 80.0));

          await tester.sendKeyEvent(LogicalKeyboardKey.arrowLeft);
          await tester.pump();
          expect(range, (21.0, 80.0));

          await tester.sendKeyEvent(LogicalKeyboardKey.arrowDown);
          await tester.pump();
          expect(range, (20.0, 80.0));

          await tester.sendKeyEvent(LogicalKeyboardKey.pageUp);
          await tester.pump();
          expect(range, (30.0, 80.0));

          await tester.sendKeyEvent(LogicalKeyboardKey.pageDown);
          await tester.pump();
          expect(range, (20.0, 80.0));

          await tester.sendKeyEvent(LogicalKeyboardKey.home);
          await tester.pump();
          expect(range, (0.0, 80.0));

          // End key on start thumb clamps to end (80), never exceeding end.
          await tester.sendKeyEvent(LogicalKeyboardKey.end);
          await tester.pump();
          expect(range, (80.0, 80.0));

          // Reset to (20, 80) and Tab to end thumb.
          setRangeState(() => range = (20.0, 80.0));
          await tester.pump();

          await tester.sendKeyEvent(LogicalKeyboardKey.tab);
          await tester.pump();

          await tester.sendKeyEvent(LogicalKeyboardKey.arrowLeft);
          await tester.pump();
          expect(range, (20.0, 79.0));

          await tester.sendKeyEvent(LogicalKeyboardKey.arrowDown);
          await tester.pump();
          expect(range, (20.0, 78.0));

          await tester.sendKeyEvent(LogicalKeyboardKey.arrowRight);
          await tester.pump();
          expect(range, (20.0, 79.0));

          await tester.sendKeyEvent(LogicalKeyboardKey.arrowUp);
          await tester.pump();
          expect(range, (20.0, 80.0));

          await tester.sendKeyEvent(LogicalKeyboardKey.pageUp);
          await tester.pump();
          expect(range, (20.0, 90.0));

          await tester.sendKeyEvent(LogicalKeyboardKey.pageDown);
          await tester.pump();
          expect(range, (20.0, 80.0));

          await tester.sendKeyEvent(LogicalKeyboardKey.end);
          await tester.pump();
          expect(range, (20.0, 100.0));

          // Home key on end thumb clamps to start (20), never crossing below start.
          await tester.sendKeyEvent(LogicalKeyboardKey.home);
          await tester.pump();
          expect(range, (20.0, 20.0));

          // Semantics actions on end thumb respect clamping.
          owner.performAction(endNode.id, SemanticsAction.increase);
          await tester.pump();
          expect(range, (20.0, 21.0));

          owner.performAction(endNode.id, SemanticsAction.decrease);
          await tester.pump();
          expect(range, (20.0, 20.0));
        } finally {
          semantics.dispose();
        }
      },
    );
  });
}
