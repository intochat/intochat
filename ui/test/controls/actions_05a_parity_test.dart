import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/controls.dart';
import 'package:intochat_os_flutter_shell/shell/ic_root_app.dart';
import 'package:intochat_os_flutter_shell/theme.dart';

void main() {
  Widget build05aShowcase(IcThemeData theme) {
    final menuItems = [
      const IcMenuItem(id: 'split', label: 'Open in Split', shortcut: 'Ctrl+↵'),
      const IcMenuItem(id: 'rename', label: 'Rename', shortcut: 'F2'),
      const IcMenuItem(
        id: 'move',
        label: 'Move to Space',
        submenu: [IcMenuItem(id: 'work', label: 'Work')],
      ),
      const IcMenuItem(
        id: 'delete',
        label: 'Delete Item',
        shortcut: 'Del',
        danger: true,
        dividerBefore: true,
      ),
    ];

    return IcRootApp(
      themeOverride: theme,
      home: SingleChildScrollView(
        padding: const EdgeInsets.all(16),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          spacing: 12,
          children: [
            Wrap(
              spacing: 8,
              runSpacing: 8,
              children: [
                IcButton(
                  label: 'Save',
                  tone: IcButtonTone.primary,
                  onPressed: () {},
                ),
                IcButton(
                  label: 'Manage',
                  tone: IcButtonTone.secondary,
                  onPressed: () {},
                ),
                IcButton(
                  label: 'Cancel',
                  tone: IcButtonTone.ghost,
                  onPressed: () {},
                ),
                IcButton(
                  label: 'Delete',
                  tone: IcButtonTone.dangerPrimary,
                  onPressed: () {},
                ),
                IcIconButton(
                  icon: 'plus',
                  tooltip: 'Add',
                  tone: IcButtonTone.secondary,
                  onPressed: () {},
                ),
              ],
            ),
            Wrap(
              spacing: 8,
              runSpacing: 8,
              children: [
                IcToggleButton(
                  label: 'Pin (Off)',
                  isPressed: false,
                  onChanged: (_) {},
                ),
                IcToggleButton(
                  label: 'Pinned (On)',
                  isPressed: true,
                  onChanged: (_) {},
                ),
                IcSplitButton(
                  label: 'Commit',
                  tone: IcButtonTone.primary,
                  items: menuItems,
                  onPressed: () {},
                ),
                IcDropDownButton(
                  label: 'IntoChat Auto',
                  items: menuItems,
                  onSelected: (_) {},
                ),
                IcButtonGroup(
                  items: const [
                    IcButtonGroupItem(id: 'list', label: 'List'),
                    IcButtonGroupItem(id: 'grid', label: 'Grid'),
                    IcButtonGroupItem(id: 'board', label: 'Board'),
                  ],
                  selectedId: 'list',
                  onSelected: (_) {},
                ),
                IcHyperlinkPill(
                  label: 'All API keys sealed in Vault →',
                  inlineLink: true,
                  onPressed: () {},
                ),
                IcHyperlinkPill(label: 'Orleans Docs ↗', onPressed: () {}),
              ],
            ),
            IcCommandBar(
              primary: [
                IcButton(
                  label: '+ New',
                  tone: IcButtonTone.soft,
                  size: IcControlSize.sm,
                  onPressed: () {},
                ),
                IcButton(
                  label: 'Filter',
                  tone: IcButtonTone.ghost,
                  size: IcControlSize.sm,
                  onPressed: () {},
                ),
              ],
              onOverflow: () {},
            ),
            Row(
              crossAxisAlignment: CrossAxisAlignment.start,
              spacing: 12,
              children: [
                IcMenuFlyout(items: menuItems),
                const Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  spacing: 8,
                  children: [
                    IcKeyCap(label: 'Ctrl+/', keys: ['Ctrl', '/']),
                    IcKeyCap(label: 'Esc', flat: true),
                  ],
                ),
              ],
            ),
          ],
        ),
      ),
    );
  }

  testWidgets(
    '05a · All 10 action & menu controls render cleanly in WarmPaper & WarmInk',
    (tester) async {
      for (final theme in [
        IcThemeData.warmPaper(),
        IcThemeData.obsidianInk(),
      ]) {
        await tester.pumpWidget(build05aShowcase(theme));
        await tester.pumpAndSettle();

        expect(find.text('Save'), findsOneWidget);
        expect(find.text('Pinned (On)'), findsOneWidget);
        expect(find.text('Commit'), findsOneWidget);
        expect(find.text('IntoChat Auto'), findsOneWidget);
        expect(find.text('Orleans Docs ↗'), findsOneWidget);
        expect(find.text('Delete Item'), findsOneWidget);
        expect(find.text('Del'), findsOneWidget);
        expect(find.text('Ctrl'), findsOneWidget);
        expect(find.text('Esc'), findsOneWidget);

        // Verify danger shortcut text uses fault color
        final delText = tester.widget<Text>(find.text('Del'));
        expect(delText.style?.color, theme.colors.fault);
      }
    },
  );

  test('05a · Pressed primary & dangerPrimary fills darken cleanly (no alpha wash)', () {
    for (final p in [IcPalette.warmPaper, IcPalette.obsidianInk]) {
      final priDef = p.buttonSurface(
        IcButtonTone.primary,
        hovered: false,
        pressed: false,
        enabled: true,
      );
      final priPressed = p.buttonSurface(
        IcButtonTone.primary,
        hovered: false,
        pressed: true,
        enabled: true,
      );
      expect(priPressed.fill, isNot(priDef.fill));
      expect(priPressed.fill.a, 1.0);

      final dangerDef = p.buttonSurface(
        IcButtonTone.dangerPrimary,
        hovered: false,
        pressed: false,
        enabled: true,
      );
      final dangerPressed = p.buttonSurface(
        IcButtonTone.dangerPrimary,
        hovered: false,
        pressed: true,
        enabled: true,
      );
      expect(dangerPressed.fill, isNot(dangerDef.fill));
      expect(dangerPressed.fill.a, 1.0);
    }
  });
}
