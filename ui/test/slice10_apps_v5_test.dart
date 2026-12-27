import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/core/design/ic_theme.dart';
import 'package:intochat_os_flutter_shell/core/neuron_ui/ic_view_host.dart';
import 'package:intochat_os_flutter_shell/core/neuron_ui/ui_node_parser.dart';

Widget _wrap(Widget child, {Size size = const Size(1240, 810)}) => MediaQuery(
  data: MediaQueryData(size: size),
  child: Directionality(
    textDirection: TextDirection.ltr,
    child: IcTheme(
      data: IcThemeData.warmPaper(),
      child: SizedBox(
        width: size.width,
        height: size.height,
        child: SingleChildScrollView(child: child),
      ),
    ),
  ),
);

void main() {
  testWidgets(
    'Slice 10 Calls, Browser, Gallery, DevTools & Mesh UI v5 render cleanly with 0 overflow',
    (tester) async {
      final apps = <String, Map<String, Object?>>{
        'calls': {
          'kind': 'column',
          'children': [
            {'kind': 'heading', 'value': 'Room · design-critique', 'level': 2},
            {
              'kind': 'callDock',
              'key': 'dock:calls',
              'actions': [
                {
                  'key': 'btn:mic',
                  'icon': 'mic',
                  'tooltip': 'Mic',
                  'label': 'Mic',
                },
                {
                  'key': 'btn:video',
                  'icon': 'video',
                  'tooltip': 'Camera',
                  'label': 'Camera',
                },
                {
                  'key': 'btn:share',
                  'icon': 'monitor-up',
                  'tooltip': 'Share',
                  'label': 'Share',
                },
                {
                  'key': 'btn:record',
                  'icon': 'disc',
                  'tooltip': 'Record',
                  'label': 'Record',
                  'tone': 'danger',
                },
                {
                  'key': 'btn:copy-link',
                  'icon': 'link-2',
                  'tooltip': 'Copy Link',
                  'label': 'Copy Link',
                },
                {
                  'key': 'btn:end',
                  'icon': 'phone-off',
                  'tooltip': 'End Call',
                  'label': 'End Call',
                  'tone': 'danger',
                },
              ],
            },
          ],
        },
        'browser': {
          'kind': 'splitPane',
          'ratio': 0.25,
          'leadingExtent': 240,
          'leading': {
            'kind': 'column',
            'children': [
              {'kind': 'heading', 'value': 'Arc Spaces', 'level': 3},
              {
                'kind': 'listItem',
                'key': 'tab:docs',
                'title': 'IntoChat OS Docs',
                'icon': 'globe',
                'selected': true,
              },
            ],
          },
          'trailing': {
            'kind': 'viewport',
            'key': 'viewport:browser-primary',
            'studioId': 'IntoChat OS Docs',
            'embedUrl': 'https://intochat.ai/docs/v1.6',
          },
        },
        'gallery': {
          'kind': 'column',
          'children': [
            {'kind': 'heading', 'value': 'Smart Gallery', 'level': 2},
            {
              'kind': 'mediaGrid',
              'key': 'grid:gallery-media',
              'columns': 3,
              'items': [
                {
                  'id': 'a1',
                  'title': 'hero-mascot-ino.psd',
                  'thumbnailUri': 'assets/icons/mascots/ino.png',
                  'subtitle': 'Local · Pictures',
                },
                {
                  'id': 'a2',
                  'title': 'companion-bot.glb',
                  'thumbnailUri': 'assets/icons/mascots/nyx.png',
                  'subtitle': 'Google Drive',
                },
              ],
            },
          ],
        },
        'devtools': {
          'kind': 'column',
          'children': [
            {
              'kind': 'heading',
              'value': 'DevTools Stack Launchpad',
              'level': 2,
            },
            {
              'kind': 'brandIcon',
              'key': 'brand:orleans',
              'assetId': 'assets/icons/brands/orleans.png',
              'size': 24,
            },
            {
              'kind': 'brandIcon',
              'key': 'brand:aspire',
              'assetId': 'assets/icons/brands/aspire.png',
              'size': 24,
            },
          ],
        },
        'mesh': {
          'kind': 'column',
          'children': [
            {
              'kind': 'heading',
              'value': 'My Devices & Friends Mesh',
              'level': 2,
            },
            {
              'kind': 'metricCard',
              'key': 'metric:mesh-gpu',
              'label': 'Shared GPU Inference',
              'value': '142.5 tok/s',
              'delta': 'Active',
              'deltaTone': 'success',
              'icon': 'cpu',
            },
          ],
        },
      };

      for (final size in const [Size(1240, 810), Size(760, 560)]) {
        for (final entry in apps.entries) {
          final parsed = UiNodeParser.parse(entry.value);
          await tester.pumpWidget(
            _wrap(
              IcViewHost(node: parsed, onDispatch: (_) {}),
              size: size,
            ),
          );
          await tester.pumpAndSettle();
          expect(
            tester.takeException(),
            isNull,
            reason: '${entry.key} @ $size',
          );
        }
      }
    },
  );
}
