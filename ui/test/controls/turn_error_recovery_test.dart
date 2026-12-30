import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';

import 'package:intochat_os_flutter_shell/controls.dart';
import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

void main() {
  Widget wrap(Widget child) => Directionality(
    textDirection: TextDirection.ltr,
    child: IcTheme(data: IcThemeData.warmPaper(), child: child),
  );

  group('IcTurnActivity failed tool indicators', () {
    testWidgets(
      'collapsed summary shows fault icon, fault color, and failed count without expanding',
      (tester) async {
        final theme = IcThemeData.warmPaper();
        await tester.pumpWidget(
          wrap(
            const IcTurnActivity(
              steps: [
                IcTurnActivityStep(
                  label: 'tasks_list',
                  status: 'completed',
                  outputPreview: '[]',
                ),
                IcTurnActivityStep(
                  label: 'calendar_read',
                  status: 'failed',
                  outputPreview: 'HTTP 503 upstream timeout',
                ),
              ],
            ),
          ),
        );

        expect(find.text('Used 2 tools · 1 failed'), findsOneWidget);
        final summaryText = tester.widget<Text>(
          find.text('Used 2 tools · 1 failed'),
        );
        expect(summaryText.style?.color, theme.colors.fault);

        final warningIcon = tester.widget<IcIcon>(
          find.byWidgetPredicate(
            (w) =>
                w is IcIcon &&
                w.name == 'warning' &&
                w.color == theme.colors.fault,
          ),
        );
        expect(warningIcon.name, 'warning');

        // Expanding reveals the failed step and error preview
        await tester.tap(find.text('Used 2 tools · 1 failed'));
        await tester.pump();
        expect(find.text('Calendar Read'), findsOneWidget);
        await tester.tap(find.text('Calendar Read'));
        await tester.pump();
        expect(find.text('HTTP 503 upstream timeout'), findsOneWidget);
      },
    );

    testWidgets('collapsed summary omits fault icon when all tools succeed', (
      tester,
    ) async {
      await tester.pumpWidget(
        wrap(
          const IcTurnActivity(
            steps: [
              IcTurnActivityStep(
                label: 'tasks_list',
                status: 'completed',
                outputPreview: '[]',
              ),
            ],
          ),
        ),
      );

      expect(find.text('Used 1 tool'), findsOneWidget);
      expect(
        find.byWidgetPredicate((w) => w is IcIcon && w.name == 'warning'),
        findsNothing,
      );
    });
  });

  group('IcChatBubble failed assistant turn', () {
    testWidgets(
      'renders banner, actions, and copies raw technical error details',
      (tester) async {
        String? copiedText;
        TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
            .setMockMethodCallHandler(SystemChannels.platform, (call) async {
              if (call.method == 'Clipboard.setData') {
                copiedText = (call.arguments as Map)['text'] as String?;
              }
              return null;
            });
        addTearDown(() {
          TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
              .setMockMethodCallHandler(SystemChannels.platform, null);
        });

        var switchTapped = false;
        await tester.pumpWidget(
          wrap(
            IcChatBubble(
              role: 'assistant',
              text: '',
              authorName: 'Ino',
              failed: true,
              copyText: 'HTTP 429 Too Many Requests: rate_limit_exceeded',
              errorText: 'HTTP 429 Too Many Requests: rate_limit_exceeded',
              content: [
                IcBanner(
                  title: 'Provider rate limit reached',
                  message:
                      'The AI provider is rate-limiting requests right now.',
                  tone: IcStatusTone.fault,
                  action: IcButton(
                    label: 'Retry',
                    tone: IcButtonTone.primary,
                    size: IcControlSize.sm,
                    onPressed: () {},
                  ),
                ),
              ],
              actions: [
                IcButton(
                  label: 'Switch Model',
                  tone: IcButtonTone.secondary,
                  size: IcControlSize.sm,
                  onPressed: () => switchTapped = true,
                ),
              ],
            ),
          ),
        );

        expect(find.text('Provider rate limit reached'), findsOneWidget);
        expect(find.text('Retry'), findsOneWidget);
        expect(find.text('Switch Model'), findsOneWidget);
        expect(find.text('Copy details'), findsOneWidget);

        await tester.tap(find.text('Switch Model'));
        await tester.pump();
        expect(switchTapped, isTrue);

        await tester.tap(find.text('Copy details'));
        await tester.pump();
        expect(copiedText, 'HTTP 429 Too Many Requests: rate_limit_exceeded');
        expect(find.text('Copied'), findsOneWidget);
        await tester.pump(const Duration(seconds: 2));
      },
    );
  });
}
