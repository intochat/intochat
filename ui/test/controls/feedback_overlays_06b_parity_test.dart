import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/controls.dart';
import 'package:intochat_os_flutter_shell/shell/ic_root_app.dart';
import 'package:intochat_os_flutter_shell/theme.dart';

void main() {
  Widget build06bShowcase(
    IcThemeData theme, {
    bool animate = false,
    VoidCallback? onUndo,
    VoidCallback? onDismissToast,
  }) {
    return IcRootApp(
      themeOverride: theme,
      home: SingleChildScrollView(
        padding: const EdgeInsets.all(16),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          spacing: 12,
          children: [
            IcProgressBar(value: 0.68, animate: animate),
            IcProgressBar(label: 'Syncing...', animate: animate),
            Wrap(
              spacing: 16,
              crossAxisAlignment: WrapCrossAlignment.center,
              children: [
                IcProgressRing(size: 16, animate: animate),
                IcProgressRing(size: 24, animate: animate),
                IcProgressRing(size: 32, animate: animate),
              ],
            ),
            IcSkeletonRow(animate: animate),
            IcEmptyState(
              icon: 'folder',
              title: 'No workspaces yet',
              body: 'Create a space or import a repository to get started.',
              actions: [
                IcButton(
                  label: 'Create Space',
                  tone: IcButtonTone.primary,
                  size: IcControlSize.sm,
                  onPressed: () {},
                ),
              ],
            ),
            const IcInfoBar(
              tone: IcStatusTone.accent,
              message: 'Info · IntoChat Auto-Router is active',
            ),
            const IcInfoBar(
              tone: IcStatusTone.done,
              message: 'Success · PIN-Vault sealed & synced across 3 devices',
            ),
            const IcInfoBar(
              tone: IcStatusTone.thinking,
              message: 'Warning · Ollama GPU memory at 88%',
            ),
            const IcInfoBar(
              tone: IcStatusTone.fault,
              message: 'Error · OpenAI key expired — using IntoChat Auto',
            ),
            IcToast(
              message: 'API key sealed in PIN-Vault',
              actionLabel: 'Undo',
              progress: 0.65,
              onAction: onUndo ?? () {},
              onDismiss: onDismissToast ?? () {},
            ),
            const Wrap(
              spacing: 12,
              runSpacing: 8,
              crossAxisAlignment: WrapCrossAlignment.center,
              children: [
                IcTooltipBubble(label: 'Command Center', shortcut: 'Ctrl+/'),
                IcTeachingTip(
                  title: 'NEW · Instant Model Switcher',
                  body: 'Click IC| in chat to jump between IntoChat Auto, Claude, or Ollama.',
                ),
              ],
            ),
            IcContentDialog(
              title: 'Reset PIN-Vault?',
              body: 'Revokes all local provider keys on this device. IntoChat Auto stays active.',
              actions: [
                IcButton(
                  label: 'Cancel',
                  tone: IcButtonTone.secondary,
                  size: IcControlSize.sm,
                  onPressed: () {},
                ),
                IcButton(
                  label: 'Reset Vault',
                  tone: IcButtonTone.dangerPrimary,
                  size: IcControlSize.sm,
                  onPressed: () {},
                ),
              ],
            ),
            IcDrawer(
              title: 'IcDrawer · Task #42 Inspector',
              subtitle: 'Status: Working · Assignee: VH',
              onClose: () {},
              content: const Text('Inspector body'),
            ),
            const IcPopover(
              anchor: Text('Anchor'),
              title: 'IcPopover · Quick Actions',
              open: true,
              content: Text('Pin Window · Open Diagnostics'),
            ),
          ],
        ),
      ),
    );
  }

  testWidgets(
    '06b · All 10 feedback, loading & overlay controls render cleanly in WarmPaper & WarmInk',
    (tester) async {
      for (final theme in [
        IcThemeData.warmPaper(),
        IcThemeData.obsidianInk(),
      ]) {
        await tester.pumpWidget(build06bShowcase(theme));
        await tester.pumpAndSettle();

        expect(find.text('68%'), findsOneWidget);
        expect(find.text('Syncing...'), findsOneWidget);
        expect(find.text('No workspaces yet'), findsOneWidget);
        expect(find.text('Create Space'), findsOneWidget);
        expect(find.text('API key sealed in PIN-Vault'), findsOneWidget);
        expect(find.text('Command Center'), findsOneWidget);
        expect(find.text('Ctrl+/'), findsOneWidget);
        expect(find.text('NEW · Instant Model Switcher'), findsOneWidget);
        expect(find.text('Reset PIN-Vault?'), findsOneWidget);
        expect(find.text('IcDrawer · Task #42 Inspector'), findsOneWidget);
        expect(find.text('IcPopover · Quick Actions'), findsOneWidget);

        // Verify IcTooltipBubble uses surfaceInk + inkOnInk
        final tipBox = tester.widget<Container>(
          find
              .descendant(
                of: find.byType(IcTooltipBubble),
                matching: find.byType(Container),
              )
              .first,
        );
        expect(
          (tipBox.decoration! as BoxDecoration).color,
          theme.colors.surfaceInk,
        );
        final tipText = tester.widget<Text>(find.text('Command Center'));
        expect(tipText.style?.color, theme.colors.inkOnInk);
      }
    },
  );

  testWidgets(
    '06b · Animated loading widgets tick cleanly and IcToast callbacks fire',
    (tester) async {
      var undone = false;
      var dismissed = false;

      await tester.pumpWidget(
        build06bShowcase(
          IcThemeData.warmPaper(),
          animate: true,
          onUndo: () => undone = true,
          onDismissToast: () => dismissed = true,
        ),
      );
      await tester.pump(const Duration(milliseconds: 250));

      await tester.ensureVisible(find.text('Undo'));
      await tester.tap(find.text('Undo'));
      expect(undone, isTrue);

      final closeIcon = find.descendant(
        of: find.byType(IcToast),
        matching: find.byType(IcIcon),
      );
      await tester.ensureVisible(closeIcon);
      await tester.tap(closeIcon);
      expect(dismissed, isTrue);
    },
  );
}
