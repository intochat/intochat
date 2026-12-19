import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

void main() {
  Widget wrap(Widget child) => MaterialApp(
    theme: ThemeData(
      useMaterial3: true,
      extensions: [UiColors.forPreset(IcStylePreset.warmPaper, dark: false)],
    ),
    home: Scaffold(body: Center(child: child)),
  );

  tearDown(() {
    ViewHost.debugOnContext = null;
  });

  testWidgets(
    'ViewHost fails closed without calling load when kind or name is blank',
    (tester) async {
      var loads = 0;

      await tester.pumpWidget(
        wrap(
          ViewHost(
            kind: '   ',
            name: 'owner/apps/demo/view',
            overrides: ViewHostOverrides(
              load: (_, _) async {
                loads++;
                return const ErrorPayload(error: 'should not load');
              },
            ),
          ),
        ),
      );
      await tester.pump();

      expect(loads, 0);
      expect(find.text('This component cannot be displayed.'), findsOneWidget);
    },
  );

  testWidgets(
    'ViewHost fail-closed dispatch drops invalid ActAction and embedded ConfirmationAction',
    (tester) async {
      final sent = <UiAction>[];
      NodeContext? captured;
      ViewHost.debugOnContext = (_, ctx) => captured = ctx;

      await tester.pumpWidget(
        wrap(
          ViewHost(
            kind: 'view',
            name: 'owner/apps/demo/view',
            embedded: true,
            overrides: ViewHostOverrides(
              onAction: (action) async {
                sent.add(action);
                return null;
              },
              load: (_, _) async => PublishedViewPayload.fromJson({
                'generation': 1,
                'view': {
                  'title': 'Demo',
                  'acts': 'act',
                  'root': {
                    'kind': 'column',
                    'children': [
                      {
                        'kind': 'button',
                        'key': 'unbound',
                        'label': 'Unbound',
                        'enabled': true,
                      },
                      {
                        'kind': 'button',
                        'key': 'bound',
                        'label': 'Bound',
                        'enabled': true,
                        'command': {'target': 'demo', 'signal': 'run'},
                      },
                    ],
                  },
                },
              }),
            ),
          ),
        ),
      );
      await tester.pumpAndSettle();

      // Unbound button is disabled; bound button is enabled.
      final unbound = tester.widget<UiMixButton>(
        find.byKey(const ValueKey('button:unbound')),
      );
      final bound = tester.widget<UiMixButton>(
        find.byKey(const ValueKey('button:bound')),
      );
      expect(unbound.enabled, isFalse);
      expect(unbound.onPressed, isNull);
      expect(bound.enabled, isTrue);
      expect(bound.onPressed, isNotNull);

      // Direct invalid dispatch through the host's send callback fails closed.
      expect(captured, isNotNull);
      await captured!.send!(
        const ActAction(neuron: 'demo', target: ' ', signal: 'run'),
      );
      await captured!.send!(
        const ActAction(neuron: 'demo', target: 'demo', signal: ''),
      );
      await captured!.send!(
        const ConfirmationAction(planId: 'plan-1', approve: true),
      );
      expect(sent, isEmpty);

      // Valid bound button tap dispatches normally.
      await tester.tap(find.byKey(const ValueKey('button:bound')));
      await tester.pumpAndSettle();
      expect(sent, hasLength(1));
      expect((sent.single as ActAction).signal, 'run');
    },
  );
}
