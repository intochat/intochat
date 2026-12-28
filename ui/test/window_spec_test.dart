import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';

import 'package:intochat_os_flutter_shell/controls.dart';
import 'package:intochat_os_flutter_shell/runtime/window/window_spec.dart';
import 'package:intochat_os_flutter_shell/theme.dart';

void main() {
  group('WindowSpec & ScreenWindowCatalog', () {
    test('role defaults resolve clean non-bloated dimensions', () {
      final util = WindowSpec.defaultsForRole(WindowRole.utility);
      expect(util.width, 380);
      expect(util.height, 540);
      expect(util.placement, WindowPlacement.centerParent);

      final insp = WindowSpec.defaultsForRole(WindowRole.inspector);
      expect(insp.width, 940);
      expect(insp.height, 660);
      expect(insp.minWidth, 720);
      expect(insp.minHeight, 520);

      final sheet = WindowSpec.defaultsForRole(WindowRole.sheet);
      expect(sheet.width, 480);
      expect(sheet.height, 440);

      final studio = WindowSpec.defaultsForRole(WindowRole.studio);
      expect(studio.width, 1240);
      expect(studio.height, 780);
    });

    test('fromJson honors software-specific overrides and role fallbacks', () {
      final calc = WindowSpec.fromJson({
        'role': 'Utility',
        'width': 380,
        'height': 540,
        'minWidth': 340,
        'minHeight': 460,
        'placement': 'CenterParent',
      });
      expect(calc.role, WindowRole.utility);
      expect(calc.toHostArgs(), {
        'width': 380,
        'height': 540,
        'minWidth': 340,
        'minHeight': 460,
        'placement': 'centerParent',
      });

      final partial = WindowSpec.fromJson({'role': 'Inspector'});
      expect(partial.width, 940);
      expect(partial.height, 660);
      expect(partial.wirePlacement, 'centerParent');
    });

    test('ScreenWindowCatalog resolves software specs without hardcoding', () {
      final catalog = ScreenWindowCatalog();
      catalog.updateAll({
        'app.calculator': WindowSpec.fromJson({
          'role': 'Utility',
          'width': 380,
          'height': 540,
        }),
        'settings': WindowSpec.fromJson({
          'role': 'Inspector',
          'width': 940,
          'height': 660,
        }),
      });

      expect(catalog.resolve('calculator').width, 380);
      expect(catalog.resolve('app.settings').width, 940);
      expect(
        catalog.resolve('custom-studio', isStudio: true).role,
        WindowRole.studio,
      );
      expect(
        catalog.resolve('custom-secret', secure: true).role,
        WindowRole.sheet,
      );
      expect(catalog.resolve('unknown-app').role, WindowRole.workspace);
    });

    testWidgets('IcNavigationView centers reading column on wide viewports', (
      tester,
    ) async {
      await tester.binding.setSurfaceSize(const Size(1600, 900));
      addTearDown(() => tester.binding.setSurfaceSize(null));

      await tester.pumpWidget(
        IcTheme(
          data: IcThemeData.obsidianInk(),
          child: const Directionality(
            textDirection: TextDirection.ltr,
            child: IcNavigationView(
              items: [
                NavItemUiModel(
                  id: 'ai',
                  label: 'AI & Providers',
                  icon: 'sparkles',
                  selected: true,
                ),
              ],
              content: SizedBox(
                key: Key('settings-body'),
                height: 200,
                child: Text('AI & Providers'),
              ),
            ),
          ),
        ),
      );

      final rect = tester.getRect(find.byKey(const Key('settings-body')));
      // Left-aligned inside the right pane (~248px sidebar + padding, maxWidth 920)
      expect(rect.left, greaterThanOrEqualTo(248));
      expect(rect.left, lessThan(450));
      expect(rect.width, lessThanOrEqualTo(920));
      expect(tester.takeException(), isNull);
    });
  });
}
