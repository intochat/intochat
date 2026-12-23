import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/workspace/compute_usage_panel.dart';

import 'application_fixture.dart';

void main() {
  testWidgets(
    'ComputeUsagePanel queries compute endpoint for the focused brain',
    (tester) async {
      tester.view.physicalSize = const Size(1280, 800);
      tester.view.devicePixelRatio = 1;
      addTearDown(tester.view.reset);

      final f = await ApplicationFixture.start(tester);
      await tester.pumpWidget(
        MaterialApp(
          home: Scaffold(
            body: ComputeUsagePanel(
              client: f.client,
              workspaceId: f.brainId,
              workspaceName: f.brainId,
              onClose: () {},
            ),
          ),
        ),
      );
      await tester.pumpAndSettle();

      expect(find.byType(ComputeUsagePanel), findsOneWidget);
      expect(
        f.server.requests.any((r) => r.path == '/brains/${f.brainId}/compute'),
        isTrue,
      );
      await f.dispose();
    },
  );
}
