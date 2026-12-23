@Tags(['golden'])
library;

import 'dart:io';

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

import 'app_views_support.dart';

Directory _findRepositoryRoot() {
  for (var dir = Directory.current; ; dir = dir.parent) {
    if (File('${dir.path}/IntoChat.slnx').existsSync()) {
      return dir;
    }
    if (dir.parent.path == dir.path) {
      throw StateError(
        'Could not locate IntoChat.slnx above ${Directory.current.path}',
      );
    }
  }
}

void main() {
  final repoRoot = _findRepositoryRoot();

  test(
    'no static app view JSON dumps remain under src/IntoChat.OS.Apps/views',
    () {
      final viewsDir = Directory('${repoRoot.path}/src/IntoChat.OS.Apps/views');
      final files = viewsDir.existsSync()
          ? viewsDir
                .listSync(recursive: true)
                .whereType<File>()
                .where((f) => f.path.endsWith('.json'))
                .toList()
          : const <File>[];
      expect(files, isEmpty);
    },
  );

  testWidgets(
    'code-first ApplicationSurface renders cleanly in light and dark themes',
    (tester) async {
      const size = Size(900, 600);
      tester.view.physicalSize = size;
      tester.view.devicePixelRatio = 1;
      addTearDown(tester.view.resetPhysicalSize);
      addTearDown(tester.view.resetDevicePixelRatio);

      final fixture = <String, dynamic>{
        'appId': 'creator',
        'main': {
          'title': 'Creator',
          'acts': 'act',
          'root': {
            'kind': 'column',
            'gap': 12,
            'children': [
              {
                'kind': 'heading',
                'value': 'Live 3D Brain & Script Studio',
                'level': 1,
              },
              {
                'kind': 'text',
                'value': 'Code-first application surface',
                'tone': 'neutral',
              },
            ],
          },
        },
      };

      for (final theme in [
        UiTheme.light('intochat'),
        UiTheme.dark('intochat'),
      ]) {
        final (:client, :surface) = surfaceClientFromFixture(fixture);
        addTearDown(client.close);
        final session = BrainSessionController(
          brainId: 'local',
          client: client,
          knowsApp: (_) => false,
        );
        addTearDown(session.dispose);
        await tester.pumpWidget(
          MaterialApp(
            debugShowCheckedModeBanner: false,
            theme: theme,
            home: Material(
              child: SizedBox(
                width: size.width,
                height: size.height,
                child: BrainSessionScope(
                  controller: session,
                  child: ViewHost(
                    kind: surface['kind'] as String,
                    name: surface['name'] as String,
                  ),
                ),
              ),
            ),
          ),
        );
        await tester.pumpAndSettle();
        expect(tester.takeException(), isNull);
        expect(find.text('Live 3D Brain & Script Studio'), findsOneWidget);
        await tester.pumpWidget(const SizedBox());
        await tester.pump();
      }
    },
  );
}
