import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';

import 'package:intochat_os_flutter_shell/controls.dart';
import 'package:intochat_os_flutter_shell/runtime/window/window_spec.dart';
import 'package:intochat_os_flutter_shell/theme.dart';

void main() {
  group('WindowSpec & ScreenWindowCatalog', () {
    test('role defaults satisfy positive and minimum dimension invariants', () {
      for (final role in WindowRole.values) {
        final spec = WindowSpec.defaultsForRole(role);
        expect(spec.role, role);
        expect(spec.minWidth, greaterThan(0));
        expect(spec.minHeight, greaterThan(0));
        expect(spec.width, greaterThanOrEqualTo(spec.minWidth));
        expect(spec.height, greaterThanOrEqualTo(spec.minHeight));
      }

      final util = WindowSpec.defaultsForRole(WindowRole.utility);
      final sheet = WindowSpec.defaultsForRole(WindowRole.sheet);
      final studio = WindowSpec.defaultsForRole(WindowRole.studio);
      final workspace = WindowSpec.defaultsForRole(WindowRole.workspace);

      expect(util.placement, WindowPlacement.centerParent);
      expect(sheet.placement, WindowPlacement.centerParent);
      expect(studio.placement, WindowPlacement.centerMonitor);
      expect(workspace.placement, WindowPlacement.cascade);
      expect(studio.width, greaterThan(util.width));
    });

    test('fromJson honors overrides, role fallbacks, and clamps undersized dimensions', () {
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

      final inspectorDefaults = WindowSpec.defaultsForRole(
        WindowRole.inspector,
      );
      final partial = WindowSpec.fromJson({'role': 'Inspector'});
      expect(partial.width, inspectorDefaults.width);
      expect(partial.height, inspectorDefaults.height);
      expect(partial.minWidth, inspectorDefaults.minWidth);
      expect(partial.minHeight, inspectorDefaults.minHeight);
      expect(partial.wirePlacement, 'centerParent');

      final clampedExplicit = WindowSpec.fromJson({
        'role': 'Inspector',
        'width': 100,
        'height': 120,
        'minWidth': 720,
        'minHeight': 520,
      });
      expect(clampedExplicit.width, 720);
      expect(clampedExplicit.height, 520);
      expect(clampedExplicit.minWidth, 720);
      expect(clampedExplicit.minHeight, 520);

      final utilityDefaults = WindowSpec.defaultsForRole(WindowRole.utility);
      final clampedToRoleMin = WindowSpec.fromJson({
        'role': 'Utility',
        'width': 50,
        'height': 50,
      });
      expect(clampedToRoleMin.width, utilityDefaults.minWidth);
      expect(clampedToRoleMin.height, utilityDefaults.minHeight);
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
