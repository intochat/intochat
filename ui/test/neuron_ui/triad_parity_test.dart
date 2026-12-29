import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';

import 'package:intochat_os_flutter_shell/controls.dart';
import 'package:intochat_os_flutter_shell/runtime/host/ic_view_host.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';
import 'package:intochat_os_flutter_shell/wire/nodes/ui_node.dart';

void main() {
  testWidgets(
    'Triad Wave 1-3: all 9 new wire nodes, behavior fixes, and multimodal cards render cleanly',
    (tester) async {
      final dispatched = <UiCommand>[];
      final root = UiNode.parse({
        'kind': 'scrollViewer',
        'key': 'sv:triad',
        'padding': 16,
        'child': {
          'kind': 'column',
          'gap': 12,
          'children': [
            {'kind': 'text', 'value': 'HISTORY', 'role': 'group'},
            {
              'kind': 'button',
              'key': 'btn:hidden',
              'label': 'Hidden Button',
              'visible': false,
            },
            {
              'kind': 'progressBar',
              'key': 'pb:sync',
              'value': 0.65,
              'label': '65%',
              'animate': false,
            },
            {
              'kind': 'progressRing',
              'key': 'pr:sync',
              'value': 0.5,
              'animate': false,
            },
            {
              'kind': 'toast',
              'key': 'toast:saved',
              'message': 'Saved',
              'actionLabel': 'Undo',
              'onAction': {'target': '.', 'signal': 'toast.undo'},
            },
            {
              'kind': 'settingSection',
              'key': 'sec:gen',
              'eyebrow': 'General',
              'children': [
                {
                  'kind': 'settingRow',
                  'key': 'row:1',
                  'title': 'Startup',
                  'control': {
                    'kind': 'toggle',
                    'key': 't:1',
                    'label': 'On',
                    'isOn': true,
                  },
                },
              ],
            },
            {
              'kind': 'contentDialog',
              'key': 'dlg:confirm',
              'title': 'Confirm action',
              'body': 'Proceed?',
              'actions': [
                {'kind': 'button', 'key': 'btn:ok', 'label': 'OK'},
              ],
            },
            {'kind': 'infoBadge', 'count': 4},
            {'kind': 'brandAvatar', 'monogram': 'IC|', 'size': 28},
            {
              'kind': 'hydrationBanner',
              'key': 'hb:1',
              'modelName': 'LFM3-1.7B',
              'progress': 0.42,
              'speedLabel': '18 MB/s',
            },
            {
              'kind': 'menuAnchor',
              'key': 'ma:1',
              'trigger': {'kind': 'button', 'key': 'btn:m', 'label': 'Menu'},
              'items': [
                {'id': 'a', 'label': 'Alpha'},
              ],
            },
            {
              'kind': 'approvalCard',
              'key': 'ap:1',
              'id': 'ap1',
              'title': 'Approve change',
              'summary': 'Pending',
              'status': 'pending',
              'approveLabel': 'Allow once',
              'rejectLabel': 'Deny',
              'onApprove': {'target': '.', 'signal': 'ap.ok'},
              'onReject': {'target': '.', 'signal': 'ap.no'},
              'rows': [
                {'label': 'Theme', 'oldValue': 'Light', 'newValue': 'Dark'},
              ],
            },
            {
              'kind': 'emptyState',
              'title': 'Empty',
              'icon': 'sparkles',
              'suggestions': [
                {'kind': 'button', 'key': 'btn:sug', 'label': 'Try this'},
              ],
            },
            {
              'kind': 'imageGalleryCard',
              'key': 'img:1',
              'title': 'Shots',
              'images': [
                {'uri': 'local://shot.png', 'caption': 'Shot 1'},
              ],
            },
            {
              'kind': 'videoCard',
              'key': 'vid:1',
              'src': 'local://clip.mp4',
              'title': 'Demo Clip',
              'durationLabel': '0:42',
            },
            {
              'kind': 'embeddedAppCard',
              'key': 'app:1',
              'appId': 'gridcraft',
              'title': 'Q4 Budget',
              'appKind': 'artcraft',
              'interactiveByDefault': true,
            },
          ],
        },
      });

      await tester.pumpWidget(
        Directionality(
          textDirection: TextDirection.ltr,
          child: IcTheme(
            data: IcThemeData.warmPaper(),
            child: SizedBox(
              width: 1024,
              height: 800,
              child: IcViewHost(node: root, onDispatch: dispatched.add),
            ),
          ),
        ),
      );
      await tester.pump();

      expect(find.text('Hidden Button'), findsNothing);
      expect(find.byKey(const ValueKey('pb:sync')), findsOneWidget);
      expect(find.byType(IcProgressRing), findsOneWidget);
      expect(find.byType(IcToast), findsOneWidget);
      expect(find.byType(IcSettingSection), findsOneWidget);
      expect(find.byType(IcContentDialog), findsOneWidget);
      expect(find.byType(IcInfoBadge), findsOneWidget);
      expect(find.byType(IcBrandAvatar), findsOneWidget);
      expect(find.byType(IcHydrationBanner), findsOneWidget);
      expect(find.byType(IcMenuAnchor), findsOneWidget);
      expect(find.text('Allow once'), findsOneWidget);
      expect(find.text('Try this'), findsOneWidget);
      expect(find.byType(IcImageGalleryCard), findsOneWidget);
      expect(find.byType(IcVideoCard), findsOneWidget);
      expect(find.byType(IcInlineAppCard), findsOneWidget);
      expect(tester.takeException(), isNull);
    },
  );
}
