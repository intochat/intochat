import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';
import 'package:intochat_os_flutter_shell/src/nodes/actions/button_nodes.dart';

void main() {
  Widget wrap(Widget child) => MaterialApp(
    theme: ThemeData(
      useMaterial3: true,
      extensions: [UiColors.forPreset(IcStylePreset.warmPaper, dark: false)],
    ),
    home: Scaffold(body: Center(child: child)),
  );

  ButtonNode makeButton({
    required String key,
    Command? command,
    IntentNode? intent,
    bool enabled = true,
  }) => ButtonNode(
    key: key,
    label: 'Click $key',
    command: command,
    intent: intent,
    enabled: enabled,
    tone: 'neutral',
    automationName: key,
    tooltip: null,
    visible: true,
    style: 'primary',
    icon: null,
    small: false,
    variant: ButtonVariant.primary,
    size: ControlSize.md,
    loading: false,
    leading: null,
    trailing: null,
  );

  IconButtonNode makeIconButton({
    required String key,
    Command? command,
    IntentNode? intent,
    bool enabled = true,
  }) => IconButtonNode(
    key: key,
    icon: 'check',
    tooltip: 'Tip $key',
    command: command,
    intent: intent,
    enabled: enabled,
    automationName: key,
    visible: true,
    style: null,
  );

  testWidgets(
    'ButtonNode with null command and null intent renders disabled (zero-dead-button gate)',
    (tester) async {
      final dispatched = <UiAction>[];
      final ctx = NodeContext(
        view: 'owner/apps/demo/view',
        send: (action) async {
          dispatched.add(action);
          return null;
        },
      );

      await tester.pumpWidget(wrap(renderButton(makeButton(key: 'dead'), ctx)));

      final mixButton = tester.widget<UiMixButton>(
        find.byKey(const ValueKey('button:dead')),
      );
      expect(mixButton.enabled, isFalse);
      expect(mixButton.onPressed, isNull);
      expect(dispatched, isEmpty);
    },
  );

  testWidgets(
    'ButtonNode with empty or whitespace command target/signal and null intent renders disabled',
    (tester) async {
      final ctx = NodeContext(
        view: 'owner/apps/demo/view',
        send: (_) async => null,
      );

      await tester.pumpWidget(
        wrap(
          Column(
            children: [
              renderButton(
                makeButton(
                  key: 'empty_target',
                  command: const Command(
                    target: '   ',
                    signal: 'save',
                    args: null,
                    props: null,
                  ),
                ),
                ctx,
              ),
              renderButton(
                makeButton(
                  key: 'empty_signal',
                  command: const Command(
                    target: 'app',
                    signal: '',
                    args: null,
                    props: null,
                  ),
                ),
                ctx,
              ),
            ],
          ),
        ),
      );

      final emptyTarget = tester.widget<UiMixButton>(
        find.byKey(const ValueKey('button:empty_target')),
      );
      final emptySignal = tester.widget<UiMixButton>(
        find.byKey(const ValueKey('button:empty_signal')),
      );
      expect(emptyTarget.enabled, isFalse);
      expect(emptyTarget.onPressed, isNull);
      expect(emptySignal.enabled, isFalse);
      expect(emptySignal.onPressed, isNull);
    },
  );

  testWidgets(
    'ButtonNode with valid command renders enabled and dispatches ActAction',
    (tester) async {
      final dispatched = <UiAction>[];
      final ctx = NodeContext(
        view: 'owner/apps/demo/view',
        send: (action) async {
          dispatched.add(action);
          return null;
        },
      );

      await tester.pumpWidget(
        wrap(
          renderButton(
            makeButton(
              key: 'live',
              command: const Command(
                target: 'demo',
                signal: 'save',
                args: null,
                props: null,
              ),
            ),
            ctx,
          ),
        ),
      );

      final mixButton = tester.widget<UiMixButton>(
        find.byKey(const ValueKey('button:live')),
      );
      expect(mixButton.enabled, isTrue);
      expect(mixButton.onPressed, isNotNull);

      await tester.tap(find.byKey(const ValueKey('button:live')));
      await tester.pumpAndSettle();

      expect(dispatched, hasLength(1));
      final act = dispatched.single as ActAction;
      expect(act.target, 'demo');
      expect(act.signal, 'save');
    },
  );

  testWidgets(
    'ButtonNode with client-local intent and null command renders enabled',
    (tester) async {
      final ctx = NodeContext(
        view: 'owner/apps/demo/view',
        send: (_) async => null,
      );

      await tester.pumpWidget(
        wrap(
          renderButton(
            makeButton(
              key: 'intent_only',
              intent: IntentNode(
                intentKind: IntentKind.values.first,
                arg: 'hello',
              ),
            ),
            ctx,
          ),
        ),
      );

      final mixButton = tester.widget<UiMixButton>(
        find.byKey(const ValueKey('button:intent_only')),
      );
      expect(mixButton.enabled, isTrue);
      expect(mixButton.onPressed, isNotNull);
    },
  );

  testWidgets(
    'IconButtonNode enforces zero-dead-button gate for unbound vs bound commands',
    (tester) async {
      final ctx = NodeContext(
        view: 'owner/apps/demo/view',
        send: (_) async => null,
      );

      await tester.pumpWidget(
        wrap(
          Row(
            mainAxisSize: MainAxisSize.min,
            children: [
              renderIconButton(makeIconButton(key: 'dead_icon'), ctx),
              renderIconButton(
                makeIconButton(
                  key: 'live_icon',
                  command: const Command(
                    target: 'demo',
                    signal: 'refresh',
                    args: null,
                    props: null,
                  ),
                ),
                ctx,
              ),
            ],
          ),
        ),
      );

      final deadIcon = tester.widget<UiGhostIconButton>(
        find.byKey(const ValueKey('iconButton:dead_icon')),
      );
      final liveIcon = tester.widget<UiGhostIconButton>(
        find.byKey(const ValueKey('iconButton:live_icon')),
      );
      expect(deadIcon.onPressed, isNull);
      expect(liveIcon.onPressed, isNotNull);
    },
  );
}
