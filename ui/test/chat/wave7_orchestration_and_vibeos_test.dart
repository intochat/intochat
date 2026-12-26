import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/src/chat/widgets/orchestration_swarm_panel.dart';
import 'package:intochat_os_flutter_shell/src/chat/widgets/vibe_app_canvas_card.dart';
import 'package:intochat_os_flutter_shell/src/theme/mix/ui_theme.dart';
import 'package:intochat_os_flutter_shell/workspace/chat/vibe_a2ui_helper.dart';

Widget _wrap(Widget child) => MaterialApp(
  theme: UiTheme.light('warm-paper'),
  home: Scaffold(body: SingleChildScrollView(child: child)),
);

void main() {
  group('vibe_a2ui_helper', () {
    test('extracts valid <a2ui> blocks and strips them from prose', () {
      const message = '''
Here is your live tracker:
<a2ui>
{
  "id": "sprint-pulse",
  "title": "Sprint Pulse",
  "subtitle": "Live velocity monitor",
  "components": [
    {"id": "c1", "kind": "metric", "label": "Velocity", "value": "42 pts"},
    {"id": "c2", "kind": "list", "label": "Blockers", "items": ["API auth", "CI flake"]}
  ]
}
</a2ui>
Let me know if you want to fork it.
''';
      final specs = extractVibeA2UiSpecs(message);
      expect(specs, hasLength(1));
      expect(specs.first.id, 'sprint-pulse');
      expect(specs.first.title, 'Sprint Pulse');
      expect(specs.first.subtitle, 'Live velocity monitor');
      expect(specs.first.components, hasLength(2));
      expect(specs.first.components[0].kind, VibeA2UiComponentKind.metric);
      expect(specs.first.components[1].kind, VibeA2UiComponentKind.list);
      expect(specs.first.components[1].items, ['API auth', 'CI flake']);

      final stripped = stripVibeA2UiBlocks(message);
      expect(stripped, contains('Here is your live tracker:'));
      expect(stripped, contains('Let me know if you want to fork it.'));
      expect(stripped, isNot(contains('<a2ui>')));
    });

    test('ignores malformed <a2ui> blocks safely', () {
      const message = '<a2ui>{not-json}</a2ui>';
      expect(extractVibeA2UiSpecs(message), isEmpty);
    });
  });

  group('OrchestrationSwarmPanel', () {
    testWidgets('renders 7-lens EGM badge, steps, and P/R/Esc controls', (
      tester,
    ) async {
      var paused = 0;
      var resumed = 0;
      var cancelled = 0;

      const egm = EgmHarnessSummary(
        overall: EgmVerdictKind.pass,
        lenses: [
          EgmLensResult(lens: 'Safety', verdict: EgmVerdictKind.pass),
          EgmLensResult(lens: 'Policy', verdict: EgmVerdictKind.pass),
          EgmLensResult(lens: 'Cost', verdict: EgmVerdictKind.pass),
          EgmLensResult(lens: 'Latency', verdict: EgmVerdictKind.warn),
          EgmLensResult(lens: 'Privacy', verdict: EgmVerdictKind.pass),
          EgmLensResult(lens: 'Grounding', verdict: EgmVerdictKind.pass),
          EgmLensResult(lens: 'Coherence', verdict: EgmVerdictKind.pass),
        ],
      );

      await tester.pumpWidget(
        _wrap(
          OrchestrationSwarmPanel(
            tier: OrchestrationTier.swarm,
            egm: egm,
            autofocus: true,
            steps: const [
              SwarmStepItem(
                id: 's1',
                specialist: 'Planner',
                summary: 'Decomposed into 3 sub-tasks',
                status: SwarmStepStatus.completed,
                durationMs: 120,
              ),
              SwarmStepItem(
                id: 's2',
                specialist: 'Coder',
                summary: 'Generating VibeOS card',
                status: SwarmStepStatus.running,
              ),
            ],
            onPause: () => paused++,
            onResume: () => resumed++,
            onCancel: () => cancelled++,
          ),
        ),
      );

      expect(find.text('Swarm Topology'), findsOneWidget);
      expect(find.text('EGM Pass (7/7)'), findsOneWidget);
      expect(find.text('Planner'), findsOneWidget);
      expect(find.text('Coder'), findsOneWidget);

      await tester.sendKeyEvent(LogicalKeyboardKey.keyP);
      await tester.sendKeyEvent(LogicalKeyboardKey.keyR);
      await tester.sendKeyEvent(LogicalKeyboardKey.escape);
      await tester.pump();

      expect(paused, 1);
      expect(resumed, 1);
      expect(cancelled, 1);
    });
  });

  group('VibeAppCanvasCard', () {
    testWidgets(
      'renders components and handles Pin, Fork, and Open in Window',
      (tester) async {
        VibeA2UiSpec? pinned;
        VibeA2UiSpec? opened;
        String? forkPrompt;

        const spec = VibeA2UiSpec(
          id: 'budget-mini',
          title: 'Budget Mini',
          subtitle: 'Monthly burn rate',
          components: [
            VibeA2UiComponent(
              id: 'm1',
              kind: VibeA2UiComponentKind.metric,
              label: 'Remaining',
              value: r'$4,200',
            ),
          ],
          rawJson: '{}',
        );

        await tester.pumpWidget(
          _wrap(
            VibeAppCanvasCard(
              spec: spec,
              onPinApp: (s) => pinned = s,
              onForkApp: (s, prompt) => forkPrompt = '${s.id}:$prompt',
              onOpenInWindow: (s) => opened = s,
            ),
          ),
        );

        expect(find.text('Budget Mini'), findsOneWidget);
        expect(find.text(r'$4,200'), findsOneWidget);

        await tester.tap(find.byKey(const ValueKey('vibe-app-pin-btn')));
        await tester.tap(find.byKey(const ValueKey('vibe-app-window-btn')));
        await tester.tap(find.byKey(const ValueKey('vibe-app-fork-btn')));
        await tester.pump();

        await tester.enterText(
          find.byKey(const ValueKey('vibe-app-fork-input')),
          'Add weekly chart',
        );
        await tester.tap(find.byKey(const ValueKey('vibe-app-fork-submit')));
        await tester.pump();

        expect(pinned?.id, 'budget-mini');
        expect(opened?.id, 'budget-mini');
        expect(forkPrompt, 'budget-mini:Add weekly chart');
      },
    );
  });
}
