import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/controls.dart';
import 'package:intochat_os_flutter_shell/shell/ic_root_app.dart';
import 'package:intochat_os_flutter_shell/theme.dart';

void main() {
  Widget build06aShowcase(IcThemeData theme, {VoidCallback? onExpanderToggle}) {
    return IcRootApp(
      themeOverride: theme,
      home: SingleChildScrollView(
        padding: const EdgeInsets.all(16),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          spacing: 14,
          children: [
            IcSettingSection(
              eyebrow: 'IntoChat AI · Inset-Grouped SettingSection',
              children: [
                const IcSettingRow(
                  title: 'IntoChat Automatic · Default Engine',
                  leading: IcBrandAvatar(size: 32),
                  control: IcStatusPill(
                    label: 'Active',
                    tone: IcStatusTone.done,
                  ),
                  showDivider: false,
                ),
                IcSettingRow(
                  title: 'Intelligence Mode · Balance Speed & Depth',
                  control: IcSegmentedControl(
                    selectedId: 'auto',
                    options: const [
                      IcSelectOption(id: 'auto', label: 'Auto'),
                      IcSelectOption(id: 'fast', label: 'Fast'),
                      IcSelectOption(id: 'deep', label: 'Deep'),
                    ],
                    onChanged: (_) {},
                  ),
                  showDivider: false,
                ),
                IcSettingRow(
                  title: 'Local-First Privacy · Keep Telemetry Local',
                  control: IcToggle(
                    label: '',
                    showLabel: false,
                    value: true,
                    onChanged: (_) {},
                  ),
                  showDivider: false,
                ),
              ],
            ),
            IcExpander(
              title: 'Bring Your Own Providers (Collapsed)',
              subtitle:
                  'OpenAI, Anthropic, Gemini, OpenRouter, or local Ollama',
              icon: 'sliders-horizontal',
              trailing: const IcStatusPill(
                label: '2 connected',
                tone: IcStatusTone.done,
              ),
              onToggle: onExpanderToggle,
              content: const Text('Provider list content'),
            ),
            const IcExpander(
              title: 'Bring Your Own Providers (Expanded)',
              expanded: true,
              content: Text('OpenAI · GPT-5 (sk-proj-••••9c4e)'),
            ),
            for (final style in IcStatusStyle.values)
              Wrap(
                spacing: 8,
                runSpacing: 8,
                children: [
                  IcStatusPill(
                    label: 'Done',
                    tone: IcStatusTone.done,
                    style: style,
                  ),
                  IcStatusPill(
                    label: 'Working',
                    tone: IcStatusTone.thinking,
                    style: style,
                  ),
                  IcStatusPill(
                    label: 'Needs You',
                    tone: IcStatusTone.accent,
                    style: style,
                  ),
                  IcStatusPill(
                    label: 'Error',
                    tone: IcStatusTone.fault,
                    style: style,
                  ),
                  IcStatusPill(
                    label: 'Idle',
                    tone: IcStatusTone.neutral,
                    style: style,
                  ),
                ],
              ),
            const Wrap(
              spacing: 12,
              runSpacing: 8,
              crossAxisAlignment: WrapCrossAlignment.center,
              children: [
                IcInfoBadge(),
                IcInfoBadge(count: 3),
                IcInfoBadge(count: 142, tone: IcStatusTone.fault),
                IcPersonPicture(initials: 'VH', size: 24),
                IcPersonPicture(
                  initials: 'AL',
                  size: 32,
                  tone: IcStatusTone.done,
                ),
                IcPersonPicture(
                  name: 'Max Keller',
                  size: 40,
                  tone: IcStatusTone.thinking,
                ),
                IcAvatarGroup(
                  avatars: [
                    IcPersonPicture(initials: 'VH'),
                    IcPersonPicture(initials: 'AL', tone: IcStatusTone.done),
                  ],
                  overflowCount: 4,
                ),
                IcBrandAvatar(size: 24),
                IcBrandAvatar(size: 32),
                IcAppTile(icon: 'box', size: 36),
              ],
            ),
          ],
        ),
      ),
    );
  }

  testWidgets(
    '06a · All 8 settings, disclosure, status & identity controls render cleanly in WarmPaper & WarmInk',
    (tester) async {
      for (final theme in [
        IcThemeData.warmPaper(),
        IcThemeData.obsidianInk(),
      ]) {
        await tester.pumpWidget(build06aShowcase(theme));
        await tester.pumpAndSettle();

        expect(
          find.text('INTOCHAT AI · INSET-GROUPED SETTINGSECTION'),
          findsOneWidget,
        );
        expect(find.text('Active'), findsOneWidget);
        expect(find.text('2 connected'), findsOneWidget);
        expect(find.text('OpenAI · GPT-5 (sk-proj-••••9c4e)'), findsOneWidget);
        expect(find.text('3'), findsOneWidget);
        expect(find.text('99+'), findsOneWidget);
        expect(find.text('MK'), findsOneWidget);
        expect(find.text('+4'), findsOneWidget);

        // Verify WCAG AAA status pill label uses theme.colors.ink
        final activeText = tester.widget<Text>(find.text('Active'));
        expect(activeText.style?.color, theme.colors.ink);
      }
    },
  );

  testWidgets('06a · IcExpander toggles expanded state and fires callback', (
    tester,
  ) async {
    var toggled = false;
    await tester.pumpWidget(
      build06aShowcase(
        IcThemeData.warmPaper(),
        onExpanderToggle: () => toggled = true,
      ),
    );
    await tester.pumpAndSettle();

    expect(find.text('Provider list content'), findsNothing);
    await tester.tap(find.text('Bring Your Own Providers (Collapsed)'));
    await tester.pumpAndSettle();

    expect(toggled, isTrue);
    expect(find.text('Provider list content'), findsOneWidget);
  });
}
