import 'dart:ui';

import 'package:flutter_test/flutter_test.dart';

import 'application_fixture.dart';

void main() {
  testWidgets('the OsBar compute popover opens compute for the focused brain', (
    tester,
  ) async {
    tester.view.physicalSize = const Size(1280, 800);
    tester.view.devicePixelRatio = 1;
    addTearDown(tester.view.reset);

    final f = await ApplicationFixture.start(tester);
    await f.openCompute();
    expect(find.textContaining('Compute'), findsWidgets);
    expect(
      f.server.requests.any((r) => r.path == '/brains/${f.brainId}/compute'),
      isTrue,
    );
    await f.dispose();
  });
}
