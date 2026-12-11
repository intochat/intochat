import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:test/test.dart';

void main() {
  test('a published view decodes into the generated node models without static golden dumps', () {
    final view = AppView.fromJson({
      'title': 'Sample',
      'root': {
        'kind': 'column',
        'children': [
          {'kind': 'text', 'value': 'Hello'},
          {'kind': 'button', 'key': 'go', 'label': 'Go'},
        ],
      },
    });
    final root = view.root as ColumnNode;
    expect((root.children.first as TextNode).value, 'Hello');
    expect((root.children.last as ButtonNode).enabled, isTrue);
  });

  test('NodeContracts resolves every served shell surface kind', () {
    for (final kind in const [
      'view',
      'confirmation',
      'viewport',
      'webbrowser',
    ]) {
      expect(NodeContracts.tryResolve(kind), isNotNull, reason: kind);
    }
  });
}
