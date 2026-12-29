import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';

import 'package:intochat_os_flutter_shell/controls.dart';
import 'package:intochat_os_flutter_shell/shell/ic_root_app.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

Widget _appHarness(Widget child) =>
    IcRootApp(themeOverride: IcThemeData.warmPaper(), home: child);

bool _hasScopesRoute(WidgetTester tester, Finder finder) =>
    tester.getSemantics(finder).flagsCollection.scopesRoute;

bool _hasNamesRoute(WidgetTester tester, Finder finder) =>
    tester.getSemantics(finder).flagsCollection.namesRoute;

bool _hasLiveRegion(WidgetTester tester, Finder finder) =>
    tester.getSemantics(finder).flagsCollection.isLiveRegion;

bool _anyLiveStatusHasLiveRegion(WidgetTester tester) {
  final finder = find.byType(IcLiveStatus);
  final count = finder.evaluate().length;
  for (var i = 0; i < count; i++) {
    if (tester.getSemantics(finder.at(i)).flagsCollection.isLiveRegion) {
      return true;
    }
  }
  return false;
}

void main() {
  group('IcModalFocusScope', () {
    testWidgets(
      'traps Tab and Shift+Tab inside modal, exposes scopesRoute, and restores focus on Escape',
      (tester) async {
        final semantics = tester.ensureSemantics();
        try {
          final bgFocus = FocusNode(debugLabel: 'Background');
          final modalFirst = FocusNode(debugLabel: 'ModalFirst');
          final modalSecond = FocusNode(debugLabel: 'ModalSecond');
          addTearDown(() {
            bgFocus.dispose();
            modalFirst.dispose();
            modalSecond.dispose();
          });

          var open = false;
          late StateSetter setModalState;

          await tester.pumpWidget(
            _appHarness(
              StatefulBuilder(
                builder: (context, setState) {
                  setModalState = setState;
                  return Stack(
                    children: [
                      Focus(
                        focusNode: bgFocus,
                        child: const SizedBox(
                          width: 100,
                          height: 40,
                          child: Text('Trigger'),
                        ),
                      ),
                      if (open)
                        IcModalFocusScope(
                          label: 'Test Modal',
                          onDismiss: () => setState(() => open = false),
                          child: Column(
                            mainAxisSize: MainAxisSize.min,
                            children: [
                              Focus(
                                focusNode: modalFirst,
                                autofocus: true,
                                child: const SizedBox(
                                  width: 100,
                                  height: 40,
                                  child: Text('First'),
                                ),
                              ),
                              Focus(
                                focusNode: modalSecond,
                                child: const SizedBox(
                                  width: 100,
                                  height: 40,
                                  child: Text('Second'),
                                ),
                              ),
                            ],
                          ),
                        ),
                    ],
                  );
                },
              ),
            ),
          );

          bgFocus.requestFocus();
          await tester.pump();
          expect(bgFocus.hasPrimaryFocus, isTrue);

          setModalState(() => open = true);
          await tester.pumpAndSettle();

          expect(modalFirst.hasPrimaryFocus, isTrue);
          expect(bgFocus.hasPrimaryFocus, isFalse);

          expect(
            _hasScopesRoute(tester, find.byType(IcModalFocusScope)),
            isTrue,
          );
          expect(
            _hasNamesRoute(tester, find.byType(IcModalFocusScope)),
            isTrue,
          );

          // Tab cycles strictly within the modal.
          await tester.sendKeyEvent(LogicalKeyboardKey.tab);
          await tester.pump();
          expect(modalSecond.hasPrimaryFocus, isTrue);
          expect(bgFocus.hasPrimaryFocus, isFalse);

          await tester.sendKeyEvent(LogicalKeyboardKey.tab);
          await tester.pump();
          expect(modalFirst.hasPrimaryFocus, isTrue);
          expect(bgFocus.hasPrimaryFocus, isFalse);

          // Shift+Tab cycles backwards strictly within the modal.
          await tester.sendKeyDownEvent(LogicalKeyboardKey.shiftLeft);
          await tester.sendKeyEvent(LogicalKeyboardKey.tab);
          await tester.sendKeyUpEvent(LogicalKeyboardKey.shiftLeft);
          await tester.pump();
          expect(modalSecond.hasPrimaryFocus, isTrue);
          expect(bgFocus.hasPrimaryFocus, isFalse);

          // Escape dismisses and restores focus to bgFocus.
          await tester.sendKeyEvent(LogicalKeyboardKey.escape);
          await tester.pumpAndSettle();
          expect(open, isFalse);
          expect(bgFocus.hasPrimaryFocus, isTrue);
        } finally {
          semantics.dispose();
        }
      },
    );

    testWidgets('does not dismiss on Escape when onDismiss is null', (
      tester,
    ) async {
      final modalFocus = FocusNode(debugLabel: 'LockInput');
      addTearDown(modalFocus.dispose);

      await tester.pumpWidget(
        _appHarness(
          IcModalFocusScope(
            label: 'Sovereign Lock',
            onDismiss: null,
            child: Focus(
              focusNode: modalFocus,
              autofocus: true,
              child: const Text('Locked'),
            ),
          ),
        ),
      );
      await tester.pump();
      expect(modalFocus.hasPrimaryFocus, isTrue);

      await tester.sendKeyEvent(LogicalKeyboardKey.escape);
      await tester.pump();
      expect(find.text('Locked'), findsOneWidget);
      expect(modalFocus.hasPrimaryFocus, isTrue);
    });
  });

  group('IcModalOverlay and IcDrawer focus & semantics', () {
    testWidgets(
      'IcModalOverlay traps focus, exposes scopesRoute, and restores focus on Escape and close button',
      (tester) async {
        final semantics = tester.ensureSemantics();
        try {
          final bgFocus = FocusNode(debugLabel: 'BgTrigger');
          final inputFocus = FocusNode(debugLabel: 'ModalField');
          addTearDown(() {
            bgFocus.dispose();
            inputFocus.dispose();
          });

          var open = false;
          late StateSetter setOverlayState;

          await tester.pumpWidget(
            _appHarness(
              StatefulBuilder(
                builder: (context, setState) {
                  setOverlayState = setState;
                  return Stack(
                    children: [
                      Focus(
                        focusNode: bgFocus,
                        child: const SizedBox(
                          width: 100,
                          height: 40,
                          child: Text('Trigger'),
                        ),
                      ),
                      if (open)
                        IcModalOverlay(
                          title: 'Command Overlay',
                          onClose: () => setState(() => open = false),
                          content: IcTextBox(
                            focusNode: inputFocus,
                            autofocus: true,
                            placeholder: 'Search',
                          ),
                        ),
                    ],
                  );
                },
              ),
            ),
          );

          bgFocus.requestFocus();
          await tester.pump();
          expect(bgFocus.hasPrimaryFocus, isTrue);

          setOverlayState(() => open = true);
          await tester.pumpAndSettle();

          expect(find.text('Command Overlay'), findsOneWidget);
          expect(_hasScopesRoute(tester, find.byType(IcModalOverlay)), isTrue);

          await tester.sendKeyEvent(LogicalKeyboardKey.tab);
          await tester.pump();
          expect(bgFocus.hasPrimaryFocus, isFalse);

          // Escape dismisses and restores focus.
          await tester.sendKeyEvent(LogicalKeyboardKey.escape);
          await tester.pumpAndSettle();
          expect(find.text('Command Overlay'), findsNothing);
          expect(bgFocus.hasPrimaryFocus, isTrue);

          // Re-open and close via close button.
          setOverlayState(() => open = true);
          await tester.pumpAndSettle();
          await tester.tap(find.byType(IcIconButton));
          await tester.pumpAndSettle();
          expect(find.text('Command Overlay'), findsNothing);
          expect(bgFocus.hasPrimaryFocus, isTrue);
        } finally {
          semantics.dispose();
        }
      },
    );

    testWidgets('IcModalOverlay with onClose: null ignores Escape', (
      tester,
    ) async {
      await tester.pumpWidget(
        _appHarness(
          const IcModalOverlay(
            title: 'Hardware Lock',
            onClose: null,
            content: Text('Enter PIN'),
          ),
        ),
      );
      await tester.pumpAndSettle();

      await tester.sendKeyEvent(LogicalKeyboardKey.escape);
      await tester.pump();
      expect(find.text('Hardware Lock'), findsOneWidget);
    });

    testWidgets(
      'IcDrawer exposes scopesRoute and restores focus on Escape dismissal',
      (tester) async {
        final semantics = tester.ensureSemantics();
        try {
          final bgFocus = FocusNode(debugLabel: 'DrawerTrigger');
          addTearDown(bgFocus.dispose);

          var open = false;
          late StateSetter setDrawerState;

          await tester.pumpWidget(
            _appHarness(
              StatefulBuilder(
                builder: (context, setState) {
                  setDrawerState = setState;
                  return Stack(
                    children: [
                      Focus(
                        focusNode: bgFocus,
                        child: const SizedBox(
                          width: 100,
                          height: 40,
                          child: Text('Open Drawer'),
                        ),
                      ),
                      if (open)
                        IcDrawer(
                          title: 'Inspector',
                          onClose: () => setState(() => open = false),
                          content: const Text('Details'),
                        ),
                    ],
                  );
                },
              ),
            ),
          );

          bgFocus.requestFocus();
          await tester.pump();
          expect(bgFocus.hasPrimaryFocus, isTrue);

          setDrawerState(() => open = true);
          await tester.pumpAndSettle();
          expect(_hasScopesRoute(tester, find.byType(IcDrawer)), isTrue);

          await tester.sendKeyEvent(LogicalKeyboardKey.escape);
          await tester.pumpAndSettle();
          expect(find.text('Inspector'), findsNothing);
          expect(bgFocus.hasPrimaryFocus, isTrue);
        } finally {
          semantics.dispose();
        }
      },
    );
  });

  group('IcLiveStatus and feedback controls', () {
    testWidgets('IcLiveStatus exposes isLiveRegion without moving focus', (
      tester,
    ) async {
      final semantics = tester.ensureSemantics();
      try {
        final fieldFocus = FocusNode();
        addTearDown(fieldFocus.dispose);

        var status = 'Ready';
        late StateSetter setStatusState;

        await tester.pumpWidget(
          _appHarness(
            StatefulBuilder(
              builder: (context, setState) {
                setStatusState = setState;
                return Column(
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    Focus(
                      focusNode: fieldFocus,
                      autofocus: true,
                      child: const Text('Field'),
                    ),
                    IcLiveStatus(child: Text(status)),
                  ],
                );
              },
            ),
          ),
        );
        await tester.pump();
        expect(fieldFocus.hasPrimaryFocus, isTrue);

        setStatusState(() => status = 'Synced');
        await tester.pump();

        expect(fieldFocus.hasPrimaryFocus, isTrue);
        expect(_hasLiveRegion(tester, find.byType(IcLiveStatus)), isTrue);
      } finally {
        semantics.dispose();
      }
    });

    testWidgets('IcBanner exposes isLiveRegion', (tester) async {
      final semantics = tester.ensureSemantics();
      try {
        await tester.pumpWidget(
          _appHarness(
            const Center(
              child: IcBanner(
                title: 'Unlock failed',
                message: 'Invalid PIN. Try again.',
              ),
            ),
          ),
        );
        await tester.pump();

        expect(_hasLiveRegion(tester, find.byType(IcBanner)), isTrue);
      } finally {
        semantics.dispose();
      }
    });

    testWidgets('IcToast exposes isLiveRegion', (tester) async {
      final semantics = tester.ensureSemantics();
      try {
        await tester.pumpWidget(
          _appHarness(const Center(child: IcToast(message: 'Saved changes'))),
        );
        await tester.pump();

        expect(_hasLiveRegion(tester, find.byType(IcToast)), isTrue);
      } finally {
        semantics.dispose();
      }
    });

    testWidgets('IcHydrationBanner exposes isLiveRegion', (tester) async {
      final semantics = tester.ensureSemantics();
      try {
        await tester.pumpWidget(
          _appHarness(
            const Center(
              child: IcHydrationBanner(modelName: 'Qwen3-8B', progress: 0.5),
            ),
          ),
        );
        await tester.pump();

        expect(_hasLiveRegion(tester, find.byType(IcHydrationBanner)), isTrue);
      } finally {
        semantics.dispose();
      }
    });

    testWidgets('IcInlineSave exposes isLiveRegion when saving completes', (
      tester,
    ) async {
      final semantics = tester.ensureSemantics();
      try {
        await tester.pumpWidget(
          _appHarness(
            Center(
              child: SizedBox(
                width: 360,
                child: IcInlineSave(
                  label: 'Display name',
                  value: 'Alice',
                  onSave: (_) {},
                ),
              ),
            ),
          ),
        );
        await tester.pump();

        await tester.enterText(find.byType(EditableText), 'Bob');
        await tester.pump();
        await tester.tap(find.text('Save'));
        await tester.pump();

        expect(find.text('Saved'), findsOneWidget);
        expect(_anyLiveStatusHasLiveRegion(tester), isTrue);
      } finally {
        semantics.dispose();
      }
    });

    testWidgets('IcTextBox inline error exposes isLiveRegion', (tester) async {
      final semantics = tester.ensureSemantics();
      try {
        await tester.pumpWidget(
          _appHarness(
            const Center(
              child: SizedBox(
                width: 320,
                child: IcTextBox(label: 'Code', error: 'Use the 6 digits.'),
              ),
            ),
          ),
        );
        await tester.pump();

        expect(find.text('Use the 6 digits.'), findsOneWidget);
        expect(_hasLiveRegion(tester, find.byType(IcLiveStatus)), isTrue);
      } finally {
        semantics.dispose();
      }
    });
  });
}
