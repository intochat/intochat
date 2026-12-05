import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/workspace/chat/chat_workspace_window.dart';

import 'application_fixture.dart';

void main() {
  testWidgets('Ino opens its native chat workspace and requests target Ino', (
    tester,
  ) async {
    final f = await ApplicationFixture.start(tester);
    expect(find.byType(ChatWorkspaceWindow), findsOneWidget);
    await f.appState.activateAction({
      'kind': 'workspace',
      'application': 'ino',
      'operation': 'send',
      'input': 'hello',
    });
    await tester.pumpAndSettle();
    final request = f.server
        .requestsTo('/brains/${f.brainId}/apps/ino/request')
        .single;
    expect(request.body, {'operation': 'send', 'input': 'hello'});
    await f.dispose();
  });
}
