import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';

import 'package:intochat_os_flutter_shell/controls.dart';
import 'package:intochat_os_flutter_shell/controls/overlays/ic_hover_hint.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

Widget _wrapWithOverlay(Widget child) => Directionality(
  textDirection: TextDirection.ltr,
  child: IcTheme(
    data: IcThemeData.warmPaper(),
    child: Overlay(initialEntries: [OverlayEntry(builder: (_) => child)]),
  ),
);

void main() {
  testWidgets(
    'ActivityCenter popover inside 52px HeaderBar floats via OverlayPortal with zero overflow',
    (tester) async {
      await tester.binding.setSurfaceSize(const Size(1000, 700));
      addTearDown(() => tester.binding.setSurfaceSize(null));
      var dismissed = false;

      await tester.pumpWidget(
        _wrapWithOverlay(
          Align(
            alignment: Alignment.topCenter,
            child: IcHeaderBar(
              title: 'Chat',
              actions: [
                IcPopover(
                  open: true,
                  placement: 'below-end',
                  framed: false,
                  onDismiss: () => dismissed = true,
                  anchor: IcActivityCenterPill(
                    runningCount: 1,
                    unreadCount: 2,
                    onTap: () {},
                  ),
                  content: IcActivityCenterPopover(
                    running: const [
                      IcActivityRunningItem(
                        kind: 'download',
                        id: 'm1',
                        title: 'Qwen3-8B',
                        phase: 'downloading',
                        progress: 0.4,
                      ),
                    ],
                    notifications: const [
                      IcActivityNotificationItem(
                        id: 'n1',
                        title: 'Model Ready',
                        body: 'Verified SHA-256.',
                        category: 'ai.models',
                        actionUrl: 'intochat://settings/ai',
                      ),
                    ],
                    onAction: (_, _, _) {},
                    onClose: () => dismissed = true,
                  ),
                ),
              ],
            ),
          ),
        ),
      );
      await tester.pumpAndSettle();

      expect(tester.takeException(), isNull);
      expect(find.text('Qwen3-8B'), findsOneWidget);

      await tester.tapAt(const Offset(50, 600));
      await tester.pumpAndSettle();
      expect(dismissed, isTrue);
    },
  );

  testWidgets(
    'IcChatComposer popover floats over timeline without shifting composer',
    (tester) async {
      await tester.binding.setSurfaceSize(const Size(1000, 700));
      addTearDown(() => tester.binding.setSurfaceSize(null));
      var dismissed = false;

      await tester.pumpWidget(
        _wrapWithOverlay(
          Align(
            alignment: Alignment.bottomCenter,
            child: IcChatComposer(
              modelLabel: 'IntoChat Auto',
              popoverOpen: true,
              popoverContent: const SizedBox(
                width: 320,
                height: 180,
                child: Text('Model Picker Floating'),
              ),
              onDismissPopover: () => dismissed = true,
              onSubmit: (_) {},
            ),
          ),
        ),
      );
      await tester.pumpAndSettle();

      expect(tester.takeException(), isNull);
      expect(find.text('Model Picker Floating'), findsOneWidget);

      await tester.tapAt(const Offset(20, 20));
      await tester.pumpAndSettle();
      expect(dismissed, isTrue);
    },
  );

  testWidgets(
    'IcSettingSection suppresses inner IcSettingRow bottom dividers and new parity props render',
    (tester) async {
      var videoTapped = false;
      await tester.pumpWidget(
        _wrapWithOverlay(
          SingleChildScrollView(
            child: Column(
              mainAxisSize: MainAxisSize.min,
              children: [
                IcSettingSection(
                  eyebrow: 'Visual Identity',
                  children: [
                    IcSettingRow(
                      key: const ValueKey('section-theme-row'),
                      title: 'Theme',
                      control: IcSelect(
                        label: 'Theme',
                        selectedId: 'warm-paper',
                        options: const [
                          IcSelectOption(
                            id: 'warm-paper',
                            label: 'WarmPaper',
                            icon: 'sun',
                            subtitle: 'Editorial light palette',
                          ),
                        ],
                        onChanged: (_) {},
                      ),
                    ),
                    IcSettingRow(
                      key: const ValueKey('section-density-row'),
                      title: 'Density',
                      control: IcTabs(
                        selectedId: 'a',
                        items: const [
                          IcTabItem(id: 'a', label: 'Inbox', badge: '3'),
                        ],
                        onSelect: (_) {},
                      ),
                    ),
                  ],
                ),
                const IcSettingRow(
                  key: ValueKey('standalone-row'),
                  title: 'Standalone Setting',
                  control: Text('Enabled'),
                ),
                const IcCodeBlock(
                  code: 'line 1\nline 2',
                  language: 'dart',
                  showLineNumbers: true,
                ),
                const IcApprovalCard(
                  title: 'Approve Transfer',
                  summary: 'Confirm action',
                  icon: 'shield-check',
                  status: 'pending',
                  rows: [
                    IcApprovalRow(
                      label: 'Limit',
                      oldValue: '10',
                      newValue: '20',
                      amount: r'$10',
                    ),
                  ],
                ),
                IcVideoCard(
                  src: 'clip.mp4',
                  title: 'Demo Clip',
                  onOpenInFilmCraft: () => videoTapped = true,
                ),
                const IcHoverHint(
                  message: 'Helpful hint',
                  child: Text('Hover target'),
                ),
              ],
            ),
          ),
        ),
      );
      await tester.pumpAndSettle();

      expect(tester.takeException(), isNull);
      expect(find.text('3'), findsOneWidget);
      expect(find.text(r'$10'), findsOneWidget);
      expect(find.text('line 1'), findsOneWidget);

      await tester.tap(find.bySemanticsLabel('Play Demo Clip'));
      await tester.pump();
      expect(videoTapped, isTrue);

      Finder bottomBorderIn(Key rowKey) => find.descendant(
        of: find.byKey(rowKey),
        matching: find.byWidgetPredicate((widget) {
          if (widget is! DecoratedBox) return false;
          final decoration = widget.decoration;
          if (decoration is! BoxDecoration) return false;
          final border = decoration.border;
          return border is Border &&
              border.bottom != BorderSide.none &&
              border.top == BorderSide.none &&
              border.left == BorderSide.none &&
              border.right == BorderSide.none;
        }),
      );

      expect(bottomBorderIn(const ValueKey('standalone-row')), findsOneWidget);
      expect(bottomBorderIn(const ValueKey('section-theme-row')), findsNothing);
      expect(
        bottomBorderIn(const ValueKey('section-density-row')),
        findsNothing,
      );
    },
  );
}
