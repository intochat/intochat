import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';

import 'application_fixture.dart';

void main() {
  testWidgets('creating a workspace selects only the server returned brain', (
    tester,
  ) async {
    final f = await ApplicationFixture.start(tester);
    final created = await f.client.createWorkspace();
    await f.appState.activateAction({
      'kind': 'workspace',
      'brainId': created,
      'application': 'ino',
      'operation': 'open',
    });
    await tester.pumpAndSettle();
    expect(f.space.brain, 'created-brain');
    expect(f.space.workspace!.path.first, 'created-brain');
    expect(f.server.requestsTo('/identity/brains').first.body, isEmpty);
    await f.dispose();
  });
}
