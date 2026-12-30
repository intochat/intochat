import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/controls/inputs/ic_chat_composer.dart';
import 'package:intochat_os_flutter_shell/runtime/host/ic_view_host.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';
import 'package:intochat_os_flutter_shell/wire/nodes/ui_node.dart';

void main() {
  testWidgets(
    'IcChatComposer attach button surfaces meeting history import formats',
    (tester) async {
      await tester.pumpWidget(
        Directionality(
          textDirection: TextDirection.ltr,
          child: IcTheme(
            data: IcThemeData.warmPaper(),
            child: Center(
              child: IcChatComposer(
                placeholder: 'Ask Ino anything…',
                onAttach: () {},
                onSubmit: (_) {},
              ),
            ),
          ),
        ),
      );
      await tester.pumpAndSettle();

      expect(
        find.bySemanticsLabel(
          'Attach file or import meeting history (.ics, calendar.sqlite, plaud.sqlite)',
        ),
        findsOneWidget,
      );
      expect(tester.takeException(), isNull);
    },
  );

  testWidgets(
    'Empty hero suggestions and memory import drop zone render with zero overflow',
    (tester) async {
      final view = <String, Object?>{
        'kind': 'column',
        'gap': 16,
        'children': [
          {
            'kind': 'emptyState',
            'title': 'What do you need?',
            'body': 'Ask anything, connect Google Calendar, import .ics or .sqlite meeting history, or start a voice call.',
            'framed': false,
            'suggestions': [
              {
                'kind': 'button',
                'key': 'btn:hero-connect-calendar',
                'label': 'Connect Google Calendar',
                'variant': 'secondary',
                'icon': 'calendar',
              },
              {
                'kind': 'button',
                'key': 'btn:hero-import-history',
                'label': 'Import meeting history (.ics / .sqlite)',
                'variant': 'secondary',
                'icon': 'upload',
              },
            ],
          },
          {
            'kind': 'fileDropZone',
            'key': 'dropzone:memory-import',
            'prompt': 'Drop or select .ics, calendar.sqlite, or plaud.sqlite to import meeting history',
            'acceptHint': '.ics, calendar.sqlite, plaud.sqlite',
            'browseLabel': 'Import archive',
          },
        ],
      };

      for (final size in const [Size(1280, 820), Size(760, 560)]) {
        tester.view.physicalSize = size;
        tester.view.devicePixelRatio = 1.0;
        addTearDown(tester.view.reset);

        await tester.pumpWidget(
          Directionality(
            textDirection: TextDirection.ltr,
            child: IcTheme(
              data: IcThemeData.warmPaper(),
              child: SizedBox(
                width: size.width,
                height: size.height,
                child: IcViewHost(node: UiNode.parse(view), onDispatch: (_) {}),
              ),
            ),
          ),
        );
        await tester.pumpAndSettle();

        expect(find.text('Connect Google Calendar'), findsOneWidget);
        expect(
          find.text('Import meeting history (.ics / .sqlite)'),
          findsOneWidget,
        );
        expect(find.text('Import archive'), findsOneWidget);
        expect(tester.takeException(), isNull);
      }
    },
  );
}
