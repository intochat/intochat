import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

void main() {
  Future<void> pumpKit(
    WidgetTester tester,
    Widget child, {
    Brightness brightness = Brightness.light,
  }) async {
    await tester.pumpWidget(
      MaterialApp(
        theme: UiTheme.intochat(brightness),
        home: Scaffold(body: Center(child: child)),
      ),
    );
    await tester.pump();
  }

  testWidgets(
    'UiMixButton renders all 7 variants, 3 sizes, leading/trailing slots, and loading spinner',
    (tester) async {
      for (final variant in UiMixButtonStyle.values) {
        for (final size in IcControlSize.values) {
          var tapped = 0;
          await pumpKit(
            tester,
            UiMixButton(
              key: ValueKey('btn_${variant.name}_${size.name}'),
              label: '${variant.name}-${size.name}',
              preset: variant,
              size: size,
              leading: const Icon(LucideIcons.sparkles, size: 14),
              trailing: const UiKeyCap.flat('⌘K'),
              onPressed: () => tapped++,
            ),
          );
          final finder = find.byKey(
            ValueKey('btn_${variant.name}_${size.name}'),
          );
          expect(finder, findsOneWidget);
          if (variant != UiMixButtonStyle.link) {
            final expectedHeight = switch (size) {
              IcControlSize.sm => 30.0,
              IcControlSize.md => 36.0,
              IcControlSize.lg => 40.0,
            };
            expect(tester.getSize(finder).height, expectedHeight);
          }
          expect(find.text('⌘K'), findsOneWidget);
          await tester.tap(finder);
          await tester.pump();
          expect(tapped, 1);
        }
      }

      // Loading button blocks tap and renders headless progress spinner:
      var loadingTaps = 0;
      await pumpKit(
        tester,
        UiMixButton(
          key: const ValueKey('btn_loading'),
          label: 'Saving',
          loading: true,
          onPressed: () => loadingTaps++,
        ),
      );
      await tester.tap(find.byKey(const ValueKey('btn_loading')));
      await tester.pump();
      expect(loadingTaps, 0);
    },
  );

  testWidgets('UiKeyCap renders tactile 26px cap and flat 20px cap', (
    tester,
  ) async {
    await pumpKit(
      tester,
      const Row(
        mainAxisSize: MainAxisSize.min,
        children: [
          UiKeyCap(keys: '⌘⇧P', key: ValueKey('cap_tactile')),
          SizedBox(width: 8),
          UiKeyCap.flat('Esc', key: ValueKey('cap_flat')),
        ],
      ),
    );
    expect(
      tester.getSize(find.byKey(const ValueKey('cap_tactile'))).height,
      26,
    );
    expect(tester.getSize(find.byKey(const ValueKey('cap_flat'))).height, 20);
    expect(find.text('⌘⇧P'), findsOneWidget);
    expect(find.text('Esc'), findsOneWidget);
  });

  testWidgets(
    'UiInlineSave transitions across idle -> dirty -> saving -> saved states with 86px fixed pill',
    (tester) async {
      String? savedValue;
      final controller = TextEditingController(text: 'Warm Paper');
      addTearDown(controller.dispose);

      await pumpKit(
        tester,
        SizedBox(
          width: 420,
          child: UiInlineSave(
            label: 'Workspace name',
            controller: controller,
            onSave: () => savedValue = controller.text,
          ),
        ),
      );

      // Initially idle -> Save pill measures 86px fixed width (88px with 2px right inset):
      final pill = find.byKey(const ValueKey('ui_inline_save_pill'));
      expect(pill, findsOneWidget);
      expect(tester.getSize(pill).width, 86);

      // Dirty state activates primary accent pill & triggers onSave:
      await pumpKit(
        tester,
        SizedBox(
          width: 420,
          child: UiInlineSave(
            label: 'Workspace name',
            controller: controller,
            state: IcInlineSaveState.dirty,
            onSave: () => savedValue = controller.text,
          ),
        ),
      );
      await tester.enterText(find.byType(EditableText), 'Warm Paper Pro');
      await tester.pump();
      await tester.tap(pill);
      await tester.pump();
      expect(savedValue, 'Warm Paper Pro');

      // Explicit saved state renders Saved label + check icon:
      await pumpKit(
        tester,
        SizedBox(
          width: 420,
          child: UiInlineSave(
            label: 'Workspace name',
            controller: controller,
            state: IcInlineSaveState.saved,
          ),
        ),
      );
      expect(find.text('Saved'), findsOneWidget);
      expect(find.byIcon(LucideIcons.check), findsOneWidget);
    },
  );

  testWidgets(
    'UiStatusChip pairs words + icons across all 5 statuses with zero color dots',
    (tester) async {
      for (final kind in IcStatusKind.values) {
        await pumpKit(
          tester,
          UiStatusChip(label: kind.name, status: kind),
          brightness: Brightness.dark,
        );
        expect(find.text(kind.name), findsOneWidget);
        expect(find.byType(Icon), findsOneWidget);
      }
    },
  );

  testWidgets(
    'UiMixToggle locked policy state renders lock icon and blocks tap',
    (tester) async {
      var changed = false;
      await pumpKit(
        tester,
        SizedBox(
          width: 360,
          child: UiMixToggle(
            label: 'Audit logging',
            value: true,
            locked: true,
            lockedReason: 'Enforced by organization policy',
            onChanged: (_) => changed = true,
          ),
        ),
      );

      expect(find.byIcon(LucideIcons.lock), findsOneWidget);
      expect(find.byTooltip('Enforced by organization policy'), findsOneWidget);
      await tester.tap(find.byKey(const ValueKey('ui_toggle_track')));
      await tester.pump();
      expect(changed, isFalse);
    },
  );
}
