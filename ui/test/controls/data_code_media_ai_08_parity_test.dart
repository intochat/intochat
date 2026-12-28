import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/controls.dart';
import 'package:intochat_os_flutter_shell/shell/ic_root_app.dart';
import 'package:intochat_os_flutter_shell/theme.dart';

void main() {
  Widget build08Showcase(
    IcThemeData theme, {
    ValueChanged<String>? onSelectListRow,
    VoidCallback? onPlayVoice,
    VoidCallback? onApprove,
    VoidCallback? onReject,
  }) {
    return IcRootApp(
      themeOverride: theme,
      home: SingleChildScrollView(
        padding: const EdgeInsets.all(16),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          spacing: 12,
          children: [
            IcDataTable(
              title: '',
              columns: const ['Model', 'Status', 'Latency', 'Mode'],
              rows: const [
                ['IntoChat Auto', 'Active', '142 ms', 'Auto'],
                ['Claude Sonnet 4.6', 'Ready', '310 ms', 'BYOK'],
              ],
              sortColumn: 0,
              onSortColumn: (_) {},
              onSelectRow: (_) {},
            ),
            Row(
              crossAxisAlignment: CrossAxisAlignment.start,
              spacing: 10,
              children: [
                Expanded(
                  flex: 2,
                  child: IcListView(
                    items: const [
                      IcListRowItem(
                        id: 'settings',
                        title: 'SettingsScreen.cs',
                        trailing: '2m ago',
                      ),
                      IcListRowItem(
                        id: 'brain',
                        title: 'BrainGraphGrain.cs',
                        trailing: '14m ago',
                      ),
                    ],
                    onSelect: onSelectListRow ?? (_) {},
                  ),
                ),
                const Expanded(
                  child: IcMetricCard(
                    label: 'Orleans Mesh',
                    value: '12 Grains · Online',
                    deltaTone: 'done',
                  ),
                ),
                const Expanded(
                  child: IcMetricCard(
                    label: 'PIN-Vault',
                    value: 'AES-256 · Sealed',
                  ),
                ),
              ],
            ),
            const IcCodeBlock(
              title: 'SettingsScreen.cs · C# Diff',
              language: 'diff',
              code:
                  '  public sealed class SettingsScreen\n'
                  '- var now = DateTime.UtcNow;\n'
                  '+ var now = timeProvider.GetUtcNow();',
            ),
            Row(
              crossAxisAlignment: CrossAxisAlignment.start,
              spacing: 12,
              children: [
                const Expanded(
                  child: IcMarkdownProse(
                    text:
                        '# Design Notes\n'
                        'Inject TimeProvider in grains.\n'
                        '> Zero reflection in AOT builds.',
                  ),
                ),
                Expanded(
                  child: IcVoiceClipCard(
                    transcriptExcerpt: 'Voice Memo · IntoChat Call',
                    durationLabel: '0:14',
                    onPlay: onPlayVoice ?? () {},
                  ),
                ),
              ],
            ),
            const IcChatBubble(
              isUser: true,
              message: 'Refactor Settings to inject TimeProvider',
            ),
            const IcChatBubble(
              message: 'Replaced DateTime.UtcNow with TimeProvider and verified Release build.',
            ),
            const IcThinkingTraceCard(
              title: 'Thought for 1.8s · 2 tool calls',
              statusLabel: 'Done',
              initiallyExpanded: true,
              text: 'passenger:find_symbol → SettingsScreen · 42 ms',
            ),
            IcApprovalCard(
              title: 'Permission Required',
              scopeLabel: 'Vault Scope',
              summary: 'Seal OPENAI_API_KEY into local PIN-Vault?',
              rows: const [],
              status: 'pending',
              onReject: onReject ?? () {},
              onApprove: onApprove ?? () {},
            ),
          ],
        ),
      ),
    );
  }

  testWidgets(
    '08 · All 9 data, code, media & AI workflow cards render cleanly in WarmPaper & WarmInk',
    (tester) async {
      for (final theme in [
        IcThemeData.warmPaper(),
        IcThemeData.obsidianInk(),
      ]) {
        await tester.pumpWidget(build08Showcase(theme));
        await tester.pumpAndSettle();

        expect(find.text('IntoChat Auto'), findsOneWidget);
        expect(find.text('142 ms'), findsOneWidget);
        expect(find.text('SettingsScreen.cs'), findsOneWidget);
        expect(find.text('Orleans Mesh'), findsOneWidget);
        expect(find.text('SettingsScreen.cs · C# Diff'), findsOneWidget);
        expect(find.text('- var now = DateTime.UtcNow;'), findsOneWidget);
        expect(
          find.text('+ var now = timeProvider.GetUtcNow();'),
          findsOneWidget,
        );
        expect(find.text('Design Notes'), findsOneWidget);
        expect(find.text('Zero reflection in AOT builds.'), findsOneWidget);
        expect(find.text('Voice Memo · IntoChat Call'), findsOneWidget);
        expect(find.text('Thought for 1.8s · 2 tool calls'), findsOneWidget);
        expect(find.text('Permission Required'), findsOneWidget);
        expect(find.text('Vault Scope'), findsOneWidget);

        // Verify diff deletion/addition colors
        final delText = tester.widget<Text>(
          find.text('- var now = DateTime.UtcNow;'),
        );
        expect(delText.style?.color, theme.colors.fault);
        final addText = tester.widget<Text>(
          find.text('+ var now = timeProvider.GetUtcNow();'),
        );
        expect(addText.style?.color, theme.colors.done);
      }
    },
  );

  testWidgets(
    '08 · Interactive callbacks fire for ListView, VoiceClipCard & ApprovalCard',
    (tester) async {
      String? listId;
      var played = false;
      var approved = false;
      var rejected = false;

      await tester.pumpWidget(
        build08Showcase(
          IcThemeData.warmPaper(),
          onSelectListRow: (id) => listId = id,
          onPlayVoice: () => played = true,
          onApprove: () => approved = true,
          onReject: () => rejected = true,
        ),
      );
      await tester.pumpAndSettle();

      await tester.tap(find.text('BrainGraphGrain.cs'));
      expect(listId, 'brain');

      final playIcon = find.descendant(
        of: find.byType(IcVoiceClipCard),
        matching: find.byType(IcIcon),
      );
      await tester.ensureVisible(playIcon);
      await tester.tap(playIcon);
      expect(played, isTrue);

      await tester.ensureVisible(find.text('Approve'));
      await tester.tap(find.text('Approve'));
      expect(approved, isTrue);

      await tester.tap(find.text('Deny'));
      expect(rejected, isTrue);
    },
  );
}
