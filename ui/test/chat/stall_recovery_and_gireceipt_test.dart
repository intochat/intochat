import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/src/chat/patterns/patterns.dart';
import 'package:intochat_os_flutter_shell/workspace/chat/chat_workspace_client.dart';
import 'package:intochat_os_flutter_shell/workspace/chat/skill_bundle_card.dart';

Widget _wrap(Widget child) => MaterialApp(
  theme: ThemeData.dark(),
  home: Scaffold(body: child),
);

void main() {
  group('P4.4 Inline GiReceipt Controls & SkillBundleCard', () {
    testWidgets(
      'UiAssistantMessage renders GiReceipt micro-pill and details popover',
      (tester) async {
        const receipt = UiGiTurnReceipt(
          turnId: 'turn-42',
          usedSystemOneFastPath: true,
          activeVennHeadId: 'skill.weather-brief',
          selectedRoute: 'weather.brief',
          gateLatencyMs: 0.4,
          wokenZettelCount: 2,
          estimatedTokensOffloaded: 420,
          outcomeStatus: 'Positive',
        );

        await tester.pumpWidget(
          _wrap(
            const UiAssistantMessage(
              body: Text('Weather in Kyiv is 18°C and sunny.'),
              model: 'Qwen 14B',
              giReceipt: receipt,
              keepActionsVisible: true,
            ),
          ),
        );
        await tester.pumpAndSettle();

        final pill = find.byKey(const ValueKey('gi-receipt:turn-42'));
        expect(pill, findsOneWidget);
        expect(find.text('S1'), findsOneWidget);

        await tester.tap(
          find.byKey(const ValueKey('gi-receipt-toggle:turn-42')),
        );
        await tester.pumpAndSettle();
        expect(
          find.byKey(const ValueKey('gi-receipt-details:turn-42')),
          findsOneWidget,
        );
        expect(find.text('System-1'), findsOneWidget);
        expect(find.text('420 tokens offloaded'), findsOneWidget);
      },
    );

    testWidgets(
      'SkillBundleCard renders quiet Do it differently and Export skill actions',
      (tester) async {
        RichEmbedDto? inhibited;
        RichEmbedDto? exported;
        const embed = RichEmbedDto(
          kind: RichEmbedKind.skillBundle,
          title: 'Weather Brief',
          subtitle: '0-token deterministic weather skill',
          targetId: 'weather-brief',
          casSha256: 'abcdef1234567890',
        );

        await tester.pumpWidget(
          _wrap(
            SkillBundleCard(
              embed: embed,
              onDoItDifferently: (e) => inhibited = e,
              onExportSkill: (e) => exported = e,
            ),
          ),
        );
        await tester.pumpAndSettle();

        await tester.tap(
          find.byKey(const ValueKey('skill-bundle-inhibit:weather-brief')),
        );
        await tester.tap(
          find.byKey(const ValueKey('skill-bundle-export:weather-brief')),
        );
        await tester.pumpAndSettle();

        expect(inhibited?.targetId, 'weather-brief');
        expect(exported?.targetId, 'weather-brief');
      },
    );
  });
}
