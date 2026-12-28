import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/controls.dart';
import 'package:intochat_os_flutter_shell/shell/ic_root_app.dart';
import 'package:intochat_os_flutter_shell/theme.dart';

void main() {
  Widget build07aShowcase(
    IcThemeData theme, {
    ValueChanged<String>? onCloseTab,
    VoidCallback? onAddTab,
    ValueChanged<int>? onPageChanged,
  }) {
    return IcRootApp(
      themeOverride: theme,
      home: SingleChildScrollView(
        padding: const EdgeInsets.all(16),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          spacing: 12,
          children: [
            IcWindowTitleBar(
              title: 'IntoChat OS · Settings',
              onMinimize: () {},
              onMaximize: () {},
              onClose: () {},
            ),
            IcColoredTabStrip(
              tabs: const [
                ColoredTabUiModel(
                  id: 'chat',
                  label: 'Chat',
                  colorHex: '#1F5EFF',
                  selected: true,
                ),
                ColoredTabUiModel(
                  id: 'settings',
                  label: 'Settings',
                  colorHex: '#7C7264',
                ),
                ColoredTabUiModel(
                  id: 'devtools',
                  label: 'DevTools',
                  colorHex: '#7C7264',
                ),
              ],
              onSelect: (_) {},
              onClose: onCloseTab ?? (_) {},
              onAdd: onAddTab ?? () {},
            ),
            IcBreadcrumbBar(
              segments: const [
                BreadcrumbItemUiModel(id: 'os', label: 'IntoChat OS'),
                BreadcrumbItemUiModel(id: 'settings', label: 'Settings'),
                BreadcrumbItemUiModel(id: 'ai', label: 'AI & Providers'),
              ],
              onSelect: (_) {},
            ),
            const IcStatusBar(
              framed: true,
              leading: [
                IcStatusPill(
                  label: 'Connected · IntoChat Auto',
                  tone: IcStatusTone.done,
                  style: IcStatusStyle.compact,
                ),
              ],
              trailing: [Text('UTF-8 · 100% · .NET 11')],
            ),
            const SizedBox(
              height: 160,
              child: IcNavigationView(
                sidebarWidth: 180,
                items: [
                  NavItemUiModel(id: 'gen', label: 'General', icon: 'sliders'),
                  NavItemUiModel(
                    id: 'ai',
                    label: 'AI & Providers',
                    icon: 'sparkles',
                    selected: true,
                  ),
                ],
                content: Text('Detail content'),
              ),
            ),
            const SizedBox(
              height: 120,
              child: IcNavigationView(
                compact: true,
                items: [
                  NavItemUiModel(id: 'gen', label: 'General', icon: 'sliders'),
                  NavItemUiModel(
                    id: 'ai',
                    label: 'AI',
                    icon: 'sparkles',
                    selected: true,
                  ),
                ],
                content: Text('Compact rail content'),
              ),
            ),
            const Row(
              crossAxisAlignment: CrossAxisAlignment.start,
              spacing: 12,
              children: [
                Expanded(
                  child: IcTreeView(
                    selectedId: 'settings',
                    items: [
                      TreeItemUiModel(
                        id: 'software',
                        label: 'software/',
                        expanded: true,
                        children: [
                          TreeItemUiModel(
                            id: 'settings',
                            label: 'SettingsScreen.cs',
                          ),
                        ],
                      ),
                    ],
                  ),
                ),
                Expanded(
                  child: IcPropertyGrid(
                    entries: [
                      PropertyGridRowUiModel(
                        label: 'CornerRadius',
                        value: '12px (radius/card)',
                      ),
                      PropertyGridRowUiModel(
                        label: 'Density',
                        value: 'Comfortable (40px)',
                      ),
                    ],
                  ),
                ),
              ],
            ),
            IcPagerControl(
              currentPage: 1,
              totalPages: 12,
              onPageChanged: onPageChanged ?? (_) {},
            ),
            Row(
              crossAxisAlignment: CrossAxisAlignment.start,
              spacing: 12,
              children: [
                Expanded(
                  child: IcAppShell(
                    selectedId: 'active',
                    navItems: const [
                      IcShellNavItem(id: 'active', label: 'Active Item'),
                      IcShellNavItem(id: 'sec', label: 'Secondary Item'),
                    ],
                    pinnedFooter: const Text('Pinned Footer'),
                    inoPillLabel: 'Floating Ino Pill · Ctrl + /',
                    onInoPillPressed: () {},
                    body: const Text('Opaque WarmPaper Sheet (R=16)'),
                  ),
                ),
                const SizedBox(
                  width: 140,
                  child: IcMobileShell(body: Text('Mobile Body')),
                ),
              ],
            ),
          ],
        ),
      ),
    );
  }

  testWidgets(
    '07a · Navigation, trees, chrome & v8.1 signature shell render cleanly in WarmPaper & WarmInk',
    (tester) async {
      for (final theme in [
        IcThemeData.warmPaper(),
        IcThemeData.obsidianInk(),
      ]) {
        await tester.pumpWidget(build07aShowcase(theme));
        await tester.pumpAndSettle();

        expect(find.text('IntoChat OS · Settings'), findsOneWidget);
        expect(find.text('SettingsScreen.cs'), findsOneWidget);
        expect(find.text('CornerRadius'), findsOneWidget);
        expect(find.text('Opaque WarmPaper Sheet (R=16)'), findsOneWidget);
        expect(find.text('IC| Mobile'), findsOneWidget);

        // Verify IcAppShell renders vellum surface and 3px accent caret
        final shellContainer = tester.widget<Container>(
          find
              .descendant(
                of: find.byType(IcAppShell),
                matching: find.byType(Container),
              )
              .first,
        );
        expect(
          (shellContainer.decoration! as BoxDecoration).color,
          theme.colors.vellum,
        );
        final caretBoxes = tester
            .widgetList<Container>(
              find.descendant(
                of: find.byType(IcAppShell),
                matching: find.byType(Container),
              ),
            )
            .where((c) => c.constraints?.maxWidth == 3.0)
            .toList();
        expect(caretBoxes, isNotEmpty);
      }
    },
  );

  testWidgets('07a · Interactive pager and tab strip callbacks fire', (
    tester,
  ) async {
    int? page;
    var added = false;

    await tester.pumpWidget(
      build07aShowcase(
        IcThemeData.warmPaper(),
        onAddTab: () => added = true,
        onPageChanged: (p) => page = p,
      ),
    );
    await tester.pumpAndSettle();

    await tester.ensureVisible(find.text('2'));
    await tester.tap(find.text('2'));
    expect(page, 2);

    final plusIcons = find.descendant(
      of: find.byType(IcColoredTabStrip),
      matching: find.byType(IcIcon),
    );
    await tester.ensureVisible(plusIcons.last);
    await tester.tap(plusIcons.last);
    expect(added, isTrue);
  });
}
