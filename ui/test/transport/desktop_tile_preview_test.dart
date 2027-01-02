import 'dart:convert';

import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:intochat_os_flutter_shell/controls.dart';
import 'package:intochat_os_flutter_shell/runtime/transport/kernel_client.dart';
import 'package:intochat_os_flutter_shell/shell/tray_flyout_screen.dart';
import 'package:intochat_os_flutter_shell/shell/ic_root_app.dart';

Future<List<DesktopAppTile>> _parse(List<Map<String, Object?>> tiles) async {
  final client = KernelClient(
    baseUri: Uri.parse('http://127.0.0.1:1'),
    autoAuthenticate: false,
    httpClient: MockClient((request) async {
      expect(request.url.path, endsWith('/apps/desktop/projection'));
      return http.Response(jsonEncode({'tiles': tiles}), 200);
    }),
  );
  return (await client.fetchDesktopProjection()).tiles;
}

void main() {
  // A ready tile as the kernel writes it: without any preview field.
  const ready = {'id': 'files', 'title': 'Files', 'kind': 'compiled'};
  const preview = {
    'id': 'gridcraft',
    'title': 'GridCraft',
    'kind': 'compiled',
    'preview': true,
  };

  test('a tile is a preview only when the kernel marks it', () async {
    final tiles = await _parse([
      ready,
      preview,
      {'id': 'odd', 'title': 'Odd', 'preview': 'yes'},
    ]);

    expect(
      {for (final tile in tiles) tile.id: tile.preview},
      {'files': false, 'gridcraft': true, 'odd': false},
    );
  });

  testWidgets('the tray flyout badges the preview tile and no other', (
    tester,
  ) async {
    final tiles = (await tester.runAsync(() => _parse([ready, preview])))!;
    await tester.pumpWidget(
      IcRootApp(
        title: 'Tray',
        home: TrayFlyoutScreen(
          apps: tiles,
          onLaunchApp: (_) {},
          onOpenSettings: () {},
          onQuit: () {},
          onDismiss: () {},
        ),
      ),
    );
    await tester.pumpAndSettle();

    final badge = find.widgetWithText(IcBadge, 'Preview');
    expect(badge, findsOneWidget);

    // The badge sits under its own tile's name and inside the tile's width.
    final name = tester.getRect(find.text('GridCraft'));
    final box = tester.getRect(badge);
    expect(box.top, greaterThanOrEqualTo(name.bottom));
    expect(box.center.dx, closeTo(name.center.dx, 1));
    expect(
      (box.center.dx - tester.getRect(find.text('Files')).center.dx).abs(),
      greaterThan(30),
    );
    expect(tester.takeException(), isNull);
  });
}
