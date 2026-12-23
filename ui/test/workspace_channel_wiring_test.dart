import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;

import 'application_fixture.dart';

class _ViewportProjectionServer extends ApplicationServer {
  @override
  Future<http.StreamedResponse> send(http.BaseRequest request) async {
    if (request.url.path.endsWith('/apps/desktop/projection')) {
      requests.add(RecordedAppRequest(request.url.path, body(request)));
      final brain = request.url.pathSegments[1];
      return json({
        'windows': [
          {
            'id': 'w1',
            'appId': 'assistant',
            'title': 'Assistant',
            'viewportUri': '$brain/apps/desktop/window/w1',
            'tabs': [
              {
                'id': 'w1/0',
                'appId': 'assistant',
                'title': 'Assistant',
                'selected': true,
              },
            ],
            'activeTabId': 'w1/0',
            'isPinned': true,
            'isFavourite': false,
          },
        ],
        'focusedViewId': 'w1',
        'pins': ['assistant'],
        'tiles': [
          {'id': 'assistant', 'title': 'Assistant'},
        ],
        'openWidgets': <String>[],
        'stylePreset': 'warm-paper',
        'barLayout': 'floating-glass',
        'layoutMode': 'smart-desktop',
        'isNarrow': false,
      });
    }
    if (request.url.path.endsWith('/apps/node') &&
        request.url.queryParameters['kind'] == 'viewport') {
      requests.add(RecordedAppRequest(request.url.path, body(request)));
      final brain = request.url.pathSegments[1];
      return json({
        'revision': 1,
        'root': {'kind': 'view', 'name': '$brain/apps/assistant/surface'},
      });
    }
    return super.send(request);
  }
}

void main() {
  testWidgets(
    'opened split-pane app views watch their own neuron change signals',
    (tester) async {
      final f = await ApplicationFixture.start(
        tester,
        server: _ViewportProjectionServer(),
      );
      await f.appState.activateAction({
        'kind': 'workspace',
        'brainId': f.brainId,
        'application': 'assistant',
        'operation': 'open',
      });
      await tester.pumpAndSettle();
      expect(
        f.link.watches.any(
          (w) => w.$2.any(
            (s) =>
                s.key == 'brain-1/apps/assistant/surface' &&
                s.types.contains('FlutterViewChanged'),
          ),
        ),
        isTrue,
      );
      await f.dispose();
    },
  );
}
